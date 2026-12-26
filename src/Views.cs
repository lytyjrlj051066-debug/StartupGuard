using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using System.Diagnostics;
using System.Threading;
using H=System.Windows.HorizontalAlignment;
using V=System.Windows.VerticalAlignment;
namespace StartupGuard {
internal sealed partial class Dashboard {
    static readonly string[] States={Util.On,Util.Conditional,Util.Disabled,Util.Listed,Util.Unknown,"目标未找到","待复核"};
    static readonly string[] Actions={"新增","重新启用","变更","已禁用","移除"};
    static readonly string[] SourceIcons={"\uE8A9","\uE8B7","\uE823","\uE713","\uE950","\uECAA","\uE9D9","\uE77B","\uE8B7","\uE8A5"};
    static string Symbol(string src){int n=Array.IndexOf(Util.Sources,src);return n==-1?"\uE71D":SourceIcons[n];}
    static string Fore(string badge){
        switch(badge){
            case "已启用":case "新增":case "已读取":return Green;
            case "部分可读":case "待确认":case "待复核":case "重新启用":case "目标未找到":return Amber;
            case "已禁用":case "移除":case "已登记":return Mut;
            default:return Blue;
        }
    }
    static string Back(string badge){switch(Fore(badge)){case Green:return Mint;case Amber:return Orange;case Blue:return Pale;default:return Neutral;}}
    static Line Make(string key,string title,string sub,string category,string badge,string icon){
        return new Line{Key=key,Title=title,Sub=sub,Category=category,Badge=badge,Symbol=icon,Color=B(Fore(badge)),Tint=B(Back(badge))};
    }
    void DoRefresh(){if(working)return;SetBusy(true);if(RequestRefresh!=null)RequestRefresh();}
    void SetBusy(bool busy){working=busy;refresh.IsEnabled=!busy;refresh.Content=busy?"正在扫描…":"\u21bb   立即扫描";refresh.Width=112;}
    public void Display(Snapshot value){
        if(value.Reason=="手动复核"||value.NewCount>0)AppIcons.Reset();
        bool change=data.Items.Count!=value.Items.Count||data.Log.Count!=value.Log.Count||value.NewCount>0||value.Reason=="手动复核"||working||page==3||data.Problem!=value.Problem;
        if(!change)change=data.Items.Any(e=>e.Stale)||value.Items.Any(e=>e.Stale)||!value.Items.Select(i=>i.State+i.Status+i.Version).SequenceEqual(data.Items.Select(i=>i.State+i.Status+i.Version));
        if(value.Problem=="")data=value;
        SetBusy(false);
        warning.Visibility=value.Problem==""?Visibility.Collapsed:Visibility.Visible;warningText.Text=value.Problem;
        monitor.Text=value.Problem==""?"正在监控":"正在重试";monitor.Foreground=B(value.Problem==""?Green:Amber);
        last.Text=data.LastScan==default(DateTime)?"等待首次扫描":"最近扫描 "+data.LastScan.ToString("HH:mm:ss");
        if(change)Populate();else Footer();
    }
    void Footer(){
        int issues=data.Reports.Count(r=>r.Partial);
        if(page==1&&data.LastScan!=default(DateTime)){
            footer.Text=use.Trouble!=""?use.Trouble:!use.Enabled&&use.Observed30==0?"使用统计默认关闭。开启后仅在本机按日加密保存匹配软件的使用次数，保留 30 天。":Util.Join(use.Enabled?"统计已开启":"统计已暂停",use.FirstDate==""?"等待数据":"最早记录 "+use.FirstDate,"0 次表示未观测到使用，无数据项不参与次数比较");
            footer.ToolTip=Rule;return;
        }
        footer.Text=data.LastScan==default(DateTime)?"正在读取本机配置…":page==2?"仅保留最近 3,000 条变更。时间为发现时间，监控退出期间的变化会在下次启动时比对。":
            Util.Join("上次完整扫描 "+data.LastFull, "普通权限",issues>0?issues+" 类来源部分可见":"仅限可访问的项目","配置不代表本次已运行");
        footer.ToolTip=footer.Text;
    }
    public void Navigate(int index){
        page=index;headline.Text=Titles[page];sub.Text=Descs[page];sub.ToolTip=null;sub.Foreground=B(Mut);StyleNavigation();Clear();
    }
    void Clear(){cat=state=query=date=focusedId="";hideSolo=false;hideMicrosoft.IsChecked=false;search.Text="";debounce.Stop();Populate();}
    void Popup(Button anchor,IEnumerable<string> items,string all,Action<string> choose){
        var menu=new ContextMenu{PlacementTarget=anchor,Placement=PlacementMode.Bottom,MinWidth=160,FontSize=14,FontFamily=FontFamily};
        foreach(var s in new[]{""}.Concat(items)){
            string selected=s;var item=new MenuItem{Header=s==""?all:s,Padding=T(9,6,16,6)};item.Click+=(o,e)=>choose(selected);menu.Items.Add(item);
        }
        menu.IsOpen=true;
    }
    void StateMenu(){Popup(statePicker,page==2?Actions:States,page==2?"全部变化":"全部状态",v=>{state=v;Populate();});}
    void Metric(int index,string title,int number,string color,bool selected,Action click){
        var b=At(metrics,Btn("",click),0,index);b.Margin=T(index==0?0:5,0,index==metrics.ColumnDefinitions.Count-1?0:5);b.Height=79;b.Padding=T(15,8,10,9);
        b.Background=B(selected?Pale:Paper);b.BorderBrush=B(selected?"#8DB4F5":LineColor);b.HorizontalContentAlignment=H.Stretch;
        var g=G("a a","*");var t=At(g,Text(title,13,selected?Blue:Mut));t.ToolTip=title;
        var numberLabel=At(g,Text(number.ToString("N0"),24,color,true),1);numberLabel.FontFamily=new FontFamily("Segoe UI Semibold");numberLabel.Margin=T(0,3);
        b.Content=g;System.Windows.Automation.AutomationProperties.SetName(b,title+" "+number);
    }
    void Metrics(){
        metrics.Children.Clear();metrics.Visibility=page==3?Visibility.Collapsed:Visibility.Visible;
        if(page==0&&metrics.ColumnDefinitions.Count==4)metrics.ColumnDefinitions.Add(new ColumnDefinition{Width=Len("*")});
        if(page!=0&&metrics.ColumnDefinitions.Count==5)metrics.ColumnDefinitions.RemoveAt(4);
        if(page==3)return;
        if(page==2){
            var events=data.Log;Metric(0,"全部变更",events.Count,Ink,state==""&&date=="",()=>{date=state="";Populate();});
            Metric(1,"今天发现",events.Count(c=>Today(c.At)),Blue,date!="",()=>{date=date==""?"今天":"";state="";Populate();});
            Metric(2,"新增入口",events.Count(c=>c.Kind=="新增"),Green,state=="新增",()=>{date="";state=state=="新增"?"":"新增";Populate();});
            Metric(3,"重新启用",events.Count(c=>c.Kind=="重新启用"),Amber,state=="重新启用",()=>{date="";state=state=="重新启用"?"":"重新启用";Populate();});
        }else if(page==1){
            var groups=data.Items.GroupBy(e=>e.GroupKey).ToList();
            Metric(0,"软件与独立入口",groups.Count,Ink,!hideSolo&&state=="",()=>{hideSolo=false;state="";Populate();});
            Metric(1,"多个入口",groups.Count(g=>g.Count()>1),Blue,hideSolo,()=>{hideSolo=!hideSolo;Populate();});
            Metric(2,"含启用项",groups.Count(g=>g.Any(e=>e.State==Util.On)),Green,state==Util.On,()=>Toggle(Util.On));
            Metric(3,"含禁用项",groups.Count(g=>g.Any(e=>e.State==Util.Disabled)),Mut,state==Util.Disabled,()=>Toggle(Util.Disabled));
        }else{
            Metric(0,"全部入口",data.Items.Count,Ink,state==""&&cat==""&&query==""&&hideMicrosoft.IsChecked!=true,Clear);
            Metric(1,"已启用",data.Items.Count(e=>!e.Stale&&e.State==Util.On),Green,state==Util.On,()=>Toggle(Util.On));
            Metric(2,"条件触发",data.Items.Count(e=>!e.Stale&&e.State==Util.Conditional),Blue,state==Util.Conditional,()=>Toggle(Util.Conditional));
            Metric(3,"已禁用",data.Items.Count(e=>!e.Stale&&e.State==Util.Disabled),Mut,state==Util.Disabled,()=>Toggle(Util.Disabled));
            bool mixed=data.Items.Any(e=>e.State==Util.Unknown||e.Stale);
            Metric(4,mixed?"登记或待核实":"已登记",data.Items.Count(e=>e.Stale||e.State==Util.Listed||e.State==Util.Unknown),Mut,state=="登记或待核实",()=>Toggle("登记或待核实"));
        }
    }
    void Toggle(string v){state=state==v?"":v;Populate();}
    static bool Today(string time){return time.StartsWith(DateTime.Now.ToString("yyyy-MM-dd"));}
    bool Matches(string value){return query.Length==0||query.Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries).All(p=>value.IndexOf(p,StringComparison.OrdinalIgnoreCase)>=0);}
    bool Filter(Entry e){
        if(hideMicrosoft.IsChecked==true&&e.Company!=null&&(e.Company.IndexOf("Microsoft",StringComparison.OrdinalIgnoreCase)>=0||e.Company.Contains("微软")))return false;
        return (cat==""||cat==e.Source)&&(state==""||(state=="登记或待核实"?(e.Stale||e.State==Util.Unknown||e.State==Util.Listed):state=="待复核"?e.Stale:!e.Stale&&(state==e.State||state==e.Status)))&&(query==""||Matches(e.Search()));
    }
    static int Rank(Entry e){
        int n=Array.IndexOf(Util.Sources,e.Source);return (e.Stale?20:0)+(n==5?2:n>1&&n<5?n+1:n);
    }
    void Populate(){
        var old=resetFrequency?null:list.SelectedItem as Line;resetFrequency=false;
        DescribeUsage();
        hideMicrosoft.Visibility=page<2?Visibility.Visible:Visibility.Collapsed;
        appsFirst.Visibility=page==1?Visibility.Visible:Visibility.Collapsed;
        Metrics();Footer();
        filters.Visibility=page==3?Visibility.Collapsed:Visibility.Visible;
        body.Margin=page==3?T(0,17):T(0);
        sourcePicker.Content=(cat==""?"全部来源":cat)+"  ﹀";statePicker.Content=(state==""?page==2?"全部变化":"全部状态":state)+"  ﹀";
        sourcePicker.Foreground=B(cat==""?Ink:Blue);statePicker.Foreground=B(state==""?Ink:Blue);
        help.Text=page==2?"搜索软件、变化或日期":"搜索名称、发布者或路径";
        var rows=new List<Line>();
        if(page==0){
            foreach(var e in data.Items.Where(Filter).OrderBy(Rank).ThenBy(e=>e.Name,StringComparer.CurrentCultureIgnoreCase)){
                string badge=e.Stale?"待复核":e.State;
                var row=Make(e.Id,e.Name,Util.Join(e.When,e.Company==""?Util.FileName(e.File):e.Company),e.Source,badge,Symbol(e.Source));row.Item=e;rows.Add(row);
            }
            caption.Text="启动入口   "+rows.Count.ToString("N0")+"  /  "+data.Items.Count.ToString("N0");
        }else if(page==1){
            bool preferApps=appsFirst.IsChecked==true;
            foreach(var group in Ordered(data.Items.GroupBy(i=>i.GroupKey).Where(g=>!hideSolo||g.Count()>1).Where(g=>g.Any(Filter)),use,preferApps)){
                var f=group.First();var entries=group.OrderBy(Rank).ThenBy(e=>e.Name).ToList();int n=entries.Count(e=>e.State==Util.On&&!e.Stale);
                var label=String.Join("、",entries.Select(e=>e.Source).Distinct());
                var r=Make(group.Key,f.Group,Util.Join(n+" 项启用",f.Company!=""?f.Company:label),use.Label(group.Key,use.Days),entries.Count+" 个入口",Symbol(entries[0].Source));
                r.Group=entries;r.HasUse=use.Count(group.Key,use.Days).GetValueOrDefault()>0;rows.Add(r);
            }
            caption.Text="匹配 "+rows.Count.ToString("N0")+" 组    ·    近 "+use.Days+" 天使用次数";
        }else if(page==2){
            foreach(var c in data.Log.Where(c=>(date==""||Today(c.At))&&(cat==""||c.Row().Source==cat)&&(state==""||state==c.Kind)&&(query==""||Matches(Util.Join(c.Row().Search(),c.At,c.Fields,c.Kind))))){
                var r=Make("change:"+c.Seq,c.Row().Name,Util.Join(c.At,c.Fields),c.Row().Source,c.Kind,"\uE81C");r.Change=c;rows.Add(r);
            }
            caption.Text="共 "+rows.Count+" 条变更    ·    按发现时间倒序";
        }else{
            foreach(var c in data.Reports){
                var r=Make("report:"+c.Source,c.Source,Util.Join(c.Timing,c.Last.Length>10?c.Last.Substring(11):""),c.Count+" 个入口",c.Partial?"部分可读":"已读取",Symbol(c.Source));r.Report=c;rows.Add(r);
            }
            caption.Text="扫描来源   "+rows.Count+"  /  10";
        }
        empty.Visibility=rows.Count==0?Visibility.Visible:Visibility.Collapsed;
        empty.Text=working&&data.Reports.Count==0?"首次扫描需要一点时间…":page==2&&data.Log.Count==0?"尚未发现变更\n首次读取只建立基准，之后的变化会显示在这里。":"没有匹配的记录\n试试其他关键词或重置筛选。";
        string key=focusedId!=""?focusedId:old==null?"":old.Key;focusedId="";
        updating=true;list.ItemsSource=rows;list.SelectedItem=rows.FirstOrDefault(r=>r.Key==key)??rows.FirstOrDefault();updating=false;
        if(list.SelectedItem!=null)list.ScrollIntoView(list.SelectedItem);Details();
    }
    public void SelectEntry(string id){Navigate(0);focusedId=id;Populate();}
    internal void TestFilter(string s,string source,string mode){query=s;cat=source;state=mode;Populate();}
    internal void Pick(int n){list.SelectedIndex=n;}
}
}
