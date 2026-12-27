using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using System.Diagnostics;
using System.Threading;
using H=System.Windows.HorizontalAlignment;
namespace StartupGuard {
internal sealed partial class Dashboard {
    TextBlock Wrap(Panel p,string text,double size=14,string color=Ink,bool bold=false){
        var t=At(p,Text(text,size,color,bold));t.TextWrapping=TextWrapping.Wrap;t.TextTrimming=TextTrimming.None;t.LineHeight=Math.Ceiling(size*1.55);return t;
    }
    void Label(string value){var label=At(fields,Text(value,12.5,Mut));label.Margin=T(0,13,0,4);}
    void Pair(string name,string value){
        if(String.IsNullOrWhiteSpace(value))return;
        Label(name);var t=Wrap(fields,value,13.5);t.ToolTip="双击复制此项";t.Cursor=Cursors.Hand;t.MouseLeftButtonDown+=(s,e)=>{if(e.ClickCount==2){Copy(value,t);e.Handled=true;}};
    }
    void Copy(string value,FrameworkElement el){
        try{Clipboard.SetText(value);el.ToolTip="已复制";}catch{el.ToolTip="剪贴板暂不可用";}
    }
    void Notice(string value,bool attention=false){
        var box=At(fields,Box(attention?Orange:Pale,8,false));box.Margin=T(0,12,0,1);box.Padding=T(11,9,11,9);
        var p=Stack();box.Child=p;Wrap(p,value,12.5,attention?Amber:Blue);
    }
    void Separator(){var r=At(fields,Box(LineColor,0,false));r.Height=1;r.Margin=T(0,15,0,1);}
    void StateTag(Panel p,string name){
        var box=At(p,Box(Back(name),6,false));box.Padding=T(8,4,8,4);box.Margin=T(0,0,7,4);box.HorizontalAlignment=H.Left;
        box.Child=Text(name,12,Fore(name),true);
    }
    void EntryDetail(Entry e){
        var tags=At(fields,new WrapPanel());StateTag(tags,e.Stale?"待复核":e.State);StateTag(tags,e.Source);
        var head=Wrap(fields,e.Name,18,Ink,true);head.Margin=T(0,6,0,3);
        if(e.Company!="")Wrap(fields,e.Company,12.5,Mut);
        Notice(e.Hint(),e.Stale||e.Status=="目标未找到"||e.State==Util.Unknown);
        Pair("触发方式",Util.Join(e.When,e.Scope));
        Pair("目标文件  ·  "+e.Status,e.File==""?"没有可直接解析的目标文件":e.File);
        if(Util.Local(e.File)){
            var controls=At(fields,new WrapPanel());controls.Margin=T(0,9);
            var open=At(controls,Btn("定位文件",()=>Locate(e.File),"\uE838"));open.Height=33;open.Padding=T(9,0,9);open.Margin=T(0,0,6,5);open.IsEnabled=e.Status=="文件存在";
            var copy=At(controls,Btn("复制路径",()=>{}));copy.Padding=T(11,0,11);copy.Height=33;copy.Margin=T(0,0,0,5);
            copy.Click+=(s,x)=>{Copy(e.File,copy);copy.Content=copy.ToolTip;};
        }
        Pair("配置来源",e.Origin);
        if(!String.IsNullOrWhiteSpace(e.Command))Pair("启动命令",e.Command);
        Pair(e.TaskRules==null?"识别依据":"任务条件",e.Detail);
        if(e.Product!=""||e.Version!="")Pair("文件产品与版本",Util.Join(e.Product,e.Version));
        if(e.Status=="文件存在"&&Util.Local(e.File)){
            Label("当前文件的嵌入签名");var status=Wrap(fields,"按需离线核验，不查撤销状态或系统编录。",12.5,Mut);
            var trust=At(fields,Flat("核验签名",()=>{}));trust.HorizontalAlignment=H.Left;
            trust.Click+=(s,a)=>{
                trust.IsEnabled=false;status.Text="正在本机核验…";int id=version;
                ThreadPool.QueueUserWorkItem(o=>{
                    string result;try{result=Trust.Verify(e.File);}catch{result="暂时无法核验";}
                    if(!Dispatcher.HasShutdownStarted)Dispatcher.BeginInvoke(new Action(()=>{if(version==id){status.Text=result;trust.Visibility=Visibility.Collapsed;}}));
                });
            };
        }
        Separator();Pair("首次发现",e.First);Pair("最近配置变更",e.Changed==e.First?"首次发现后未检测到变化":e.Changed);
    }
    void Locate(string file){
        if(!Util.Local(file)||!File.Exists(file)){Notice("目标目前不可访问。",true);return;}
        try{Process.Start(new ProcessStartInfo(Path.Combine(Util.Win,"explorer.exe"),"/select,\""+file+"\""){UseShellExecute=false,WorkingDirectory=Util.Win});}
        catch{Notice("无法定位文件，可复制路径查看。",true);}
    }
    void Details(){
        version++;fields.Children.Clear();inspector.ScrollToTop();var row=list.SelectedItem as Line;
        if(row==null){
            if(page==2){
                Wrap(fields,"记录规则",17,Ink,true);Notice("只在看到配置变化时记一条，首次扫描不发送新增通知。");
                Pair("记录内容","新增、移除、重新启用、禁用、路径、参数或计划任务条件变化。");
                Pair("扫描中断时","下次启动与上一次成功的快照进行比对。中间出现又消失的入口可能无法发现。");
                Pair("保存位置",Util.Home);Pair("保留范围","最近 3,000 条变更，仅供当前 Windows 账户解密。");
            }else{Wrap(fields,"入口详情",17,Ink,true);Wrap(fields,"选择左侧记录查看来源与启动条件。",13,Mut);}
            return;
        }
        if(row.Item!=null){EntryDetail(row.Item);return;}
        if(row.Group!=null){
            StateTag(fields,row.Badge);Wrap(fields,row.Title,18,Ink,true);if(row.Sub!="")Wrap(fields,row.Sub,13,Mut);
            UsageDetails(row.Key);
            foreach(var entry in row.Group){
                var e=entry;var btn=At(fields,Btn(e.Name,()=>SelectEntry(e.Id)));btn.Height=Double.NaN;btn.HorizontalContentAlignment=H.Stretch;btn.Margin=T(0,11);btn.Padding=T(10,10,10,10);
                var st=Stack();btn.Content=st;var tag=At(st,new WrapPanel());StateTag(tag,e.Stale?"待复核":e.State);StateTag(tag,e.Source);
                Wrap(st,e.Name,13.5,Ink,true);Wrap(st,e.When,12.5,Mut);
            }
            return;
        }
        if(row.Change!=null){
            Change c=row.Change;StateTag(fields,c.Kind);Wrap(fields,row.Title,18,Ink,true);Wrap(fields,Util.Join(c.At,c.Reason),12.5,Mut);
            Notice(c.Fields,c.Kind=="重新启用");Pair("配置来源",c.Row().Origin);
            foreach(var e in new[]{c.Before,c.After}){
                if(e==null)continue;Separator();
                var title=Wrap(fields,e==c.Before?"变化前":"变化后",15,Ink,true);title.Margin=T(0,10);
                Pair("名称与状态",Util.Join(e.Name,e.State));Pair("触发条件",Util.Join(e.When,e.Scope));Pair("目标文件",e.File);Pair("命令与参数",e.Command);Pair("配置说明",e.Detail);
            }
            if(data.Items.Any(e=>e.Id==c.Row().Id)){
                var open=At(fields,Btn("查看当前入口",()=>SelectEntry(c.Row().Id)));open.Margin=T(0,18);
            }
            return;
        }
        var info=row.Report;
        StateTag(fields,info.Partial?"部分可读":"已读取");Wrap(fields,info.Source,18,Ink,true);
        if(info.Issue!="")Notice(info.Issue,true);Pair("扫描范围",info.Note);
        Pair("上次读取",info.Last);Pair("复核频率",Util.Join(info.Timing,Array.IndexOf(Util.Sources,info.Source)<6?"每 30 秒":"每 2 分钟"));
        int stale=data.Items.Count(e=>e.Source==info.Source&&e.Stale);
        Pair("本次可见",info.Count+" 个入口"+(stale==0?"":"  ·  另保留 "+stale+" 条待复核记录"));
        if(info.Count>0||stale>0){var show=At(fields,Btn("查看此类入口",()=>{Navigate(0);cat=info.Source;Populate();}));show.Margin=T(0,14);}
        Separator();Pair("权限边界","只读本机当前账户和可见的计算机配置。受保护任务、其他账户私有项或短暂出现的入口可能无法发现。");
        Pair("监控方式","常用入口优先接收变化通知，后台定期复核。退出程序后停止监控，下一次启动继续比对。");
    }
}
}
