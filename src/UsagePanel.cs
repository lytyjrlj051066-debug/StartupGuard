using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Collections.Generic;
using System.Linq;
using H=System.Windows.HorizontalAlignment;
using V=System.Windows.VerticalAlignment;
namespace StartupGuard {
internal sealed partial class Line { public bool HasUse { get;set; } }
internal sealed partial class Dashboard {
    internal Action SwitchUsage;internal Action<int,FrequencySort> SetOrdering;
    UsageView use=new UsageView();StackPanel frequencyBar;
    Button periodPicker,sortPicker,pauseTracking;
    bool resetFrequency;
    static readonly string[] Orders={"频率从高到低","频率从低到高","原有顺序"};
    const string Rule="连续在前台满 10 秒计 1 次。离开不足 5 分钟再回来不重复计数。仅统计本机启用期间可匹配的应用，不读取窗口标题或输入内容。";
    void BuildFrequencyBar(Grid top){
        frequencyBar=At(top,Stack(true),0,1);frequencyBar.Margin=T(0,0,10);frequencyBar.VerticalAlignment=V.Center;
        periodPicker=At(frequencyBar,Btn("近 7 天",()=>Popup(periodPicker,new[]{"近 30 天"},"近 7 天",s=>Choose(s==""?7:30,use.Sort))));
        sortPicker=At(frequencyBar,Btn("频率从高到低",()=>Popup(sortPicker,new[]{Orders[1],Orders[2]},Orders[0],s=>Choose(use.Days,s==""?FrequencySort.High:s==Orders[1]?FrequencySort.Low:FrequencySort.Original))));
        pauseTracking=At(frequencyBar,Btn("暂停统计",()=>{if(SwitchUsage!=null)SwitchUsage();}));
        sortPicker.Margin=T(8,0,8);sortPicker.Foreground=B(Blue);sortPicker.FontWeight=FontWeights.SemiBold;
        foreach(var btn in new[]{periodPicker,sortPicker,pauseTracking})btn.Padding=T(10,0,10);
        periodPicker.MinWidth=93;sortPicker.MinWidth=132;pauseTracking.MinWidth=87;
        periodPicker.ToolTip="包含今天在内的本地自然日。仅统计启动哨兵运行并开启统计的时间。";
        sortPicker.ToolTip="按所选期间的前台使用次数排序。无数据项目始终排在末尾。";
        pauseTracking.ToolTip=Rule;
    }
    void Choose(int days,FrequencySort order){
        if(use.Days==days&&use.Sort==order)return;
        resetFrequency=true;
        if(SetOrdering!=null)SetOrdering(days,order);
        else {use.Days=days;use.Sort=order;ApplyUsage(use,true);}
    }
    public void ApplyUsage(UsageView v,bool redraw){
        use=v??new UsageView();
        if(redraw&&page==1)Populate();
    }
    void DescribeUsage(){
        frequencyBar.Visibility=page==1?Visibility.Visible:Visibility.Collapsed;
        if(page!=1)return;
        periodPicker.Content="近 "+use.Days+" 天  ﹀";
        sortPicker.Content=Orders[(int)use.Sort]+"  ﹀";
        pauseTracking.Content=!use.Available?"统计异常":use.Enabled?"暂停统计":"开启统计";
        pauseTracking.Foreground=B(use.Enabled?Mut:Green);
        pauseTracking.IsEnabled=use.Available;
        pauseTracking.ToolTip=!use.Available?use.Trouble:use.Enabled?"暂停后保留已有次数，启动项监控继续运行。":"仅在本机统计匹配软件的前台使用次数，按日加密保存 30 天。"+Rule;
        System.Windows.Automation.AutomationProperties.SetName(pauseTracking,pauseTracking.Content.ToString());
        System.Windows.Automation.AutomationProperties.SetName(periodPicker,"近 "+use.Days+" 天");
        System.Windows.Automation.AutomationProperties.SetName(sortPicker,Orders[(int)use.Sort]);
        appsFirst.ToolTip=use.Sort==FrequencySort.Original?"优先显示登录应用，取消后按入口数量排列。":"仅在使用次数相同时优先显示登录应用。";
        int days=use.Observed(use.Days);
        string note=days==0?"尚无记录":"已统计 "+days+" 个自然日";
        sub.Text=use.Trouble!=""?use.Trouble:!use.Enabled&&use.Observed30==0?"统计未开启 · 可选的本机前台使用次数统计":Util.Join(use.Enabled?"正在统计":"统计已暂停",note,"前台满 10 秒计 1 次");
        sub.Foreground=B(use.Trouble!=""?Amber:Mut);sub.ToolTip=Rule;
    }
    void UsageDetails(string key){
        int? n=use.Count(key,use.Days);
        if(!use.Available){Notice(use.Trouble,true);return;}
        if(!n.HasValue){
            Notice(use.Observed(use.Days)==0?"所选期间尚无统计数据。":"未找到可统计的前台应用，或所选期间没有该软件的记录。不计作 0 次。");
            return;
        }
        var box=At(fields,Box(Pale,9,false));box.Margin=T(0,12);box.Padding=T(12,10,12,10);box.ToolTip=Rule;
        var grid=G("","* *");box.Child=grid;
        for(int i=0;i<2;i++){
            int days=i==0?7:30;var stack=At(grid,Stack(),0,i);bool selected=days==use.Days;
            At(stack,Text("近 "+days+" 天",12.5,selected?Blue:Mut,selected));var count=At(stack,Text(use.Label(key,days),17,selected?Blue:Ink,true));count.Margin=T(0,3);
        }
        var note=Wrap(fields,"前台满 10 秒计 1 次，离开不足 5 分钟不重复计数。",12,Mut);note.Margin=T(0,8);
    }
    internal static IEnumerable<IGrouping<string,Entry>> Ordered(IEnumerable<IGrouping<string,Entry>> groups,UsageView counts,bool preferApps){
        var order=counts.Sort;int span=counts.Days;
        return groups.OrderBy(g=>order==FrequencySort.Original||counts.Count(g.Key,span).HasValue?0:1)
            .ThenBy(g=>order==FrequencySort.Original?0:(counts.Count(g.Key,span)??0)*(order==FrequencySort.High?-1:1))
            .ThenByDescending(g=>preferApps&&g.Any(e=>e.Source==Util.Sources[0]||e.Source==Util.Sources[1]||e.Source==Util.Sources[5]))
            .ThenByDescending(g=>g.Count()).ThenBy(g=>g.First().Group).ThenBy(g=>g.Key,StringComparer.OrdinalIgnoreCase);
    }
}
}
