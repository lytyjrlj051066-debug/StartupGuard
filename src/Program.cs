using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using System.Collections.Generic;
using System.Linq;
using System.Diagnostics;
using System.Security.Principal;
using System.Runtime.InteropServices;
using Forms=System.Windows.Forms;
using Drawing=System.Drawing;
namespace StartupGuard {
internal static class Program {
    public static string Settings {get{return Path.Combine(Util.Home,"notifications.txt");}}
    public static void Record(string text){
        try{File.WriteAllText(Path.Combine(Util.Home,"运行状态.txt"),Util.Time()+"\r\n"+text,Encoding.UTF8);}catch{}
    }
    [STAThread]static void Main(string[] args){
        bool tray=Array.IndexOf(args,"--tray")>=0;
        try{
            if(LeastPrivilege.RelaunchIfNeeded(args))return;
            string name=Portable.Instance(Util.Home);
            bool first;
            using(var mutex=new Mutex(true,name,out first))
            using(var signal=new EventWaitHandle(false,EventResetMode.AutoReset,name+".show")){
                if(!first){if(!tray)signal.Set();return;}
                try{
                    try{Portable.Prepare(Util.Home);}
                    catch(Exception err){
                        Environment.ExitCode=2;
                        if(!tray)MessageBox.Show(Portable.Help+"\n"+Util.Home+"\n"+Util.Err(err),"启动哨兵",MessageBoxButton.OK,MessageBoxImage.Warning);
                        return;
                    }
                    var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
                    using(var host=new Host(app)){
                        var wait=ThreadPool.RegisterWaitForSingleObject(signal,(o,t)=>app.Dispatcher.BeginInvoke(new Action(()=>host.Show(-1))),null,Timeout.Infinite,false);
                        try{host.Begin(tray);app.Run();}finally{wait.Unregister(null);}
                    }
                }finally{mutex.ReleaseMutex();}
            }
        }catch(Exception ex){
            Environment.ExitCode=1;
            if(!tray)MessageBox.Show("启动哨兵未能以普通权限运行，请检查程序和数据目录。\n"+Util.Err(ex),"启动哨兵",MessageBoxButton.OK,MessageBoxImage.Warning);
        }
    }
}
internal sealed class Host:IDisposable{
    readonly Application app;readonly Forms.NotifyIcon tray;readonly Forms.ContextMenuStrip menu;readonly Forms.ToolStripMenuItem summary,toggle;
    readonly Drawing.Icon icon;readonly Engine engine;
    Dashboard window;Snapshot current;bool alerts=true,stopped,logged;
    readonly UsageTracker usage;
    readonly Forms.ToolStripMenuItem usageToggle;
    public Host(Application app){
        this.app=app;
        usage=new UsageTracker(Util.Home,UsageChanged);
        try{if(File.Exists(Program.Settings))alerts=File.ReadAllText(Program.Settings).Trim()!="0";}catch{}
        icon=Drawing.Icon.ExtractAssociatedIcon(System.Reflection.Assembly.GetEntryAssembly().Location);
        menu=new Forms.ContextMenuStrip{ShowImageMargin=false,Font=new Drawing.Font("Microsoft YaHei UI",10)};
        summary=(Forms.ToolStripMenuItem)menu.Items.Add("正在读取启动配置…");summary.Enabled=false;
        menu.Items.Add(new Forms.ToolStripSeparator());menu.Items.Add("启动清单",null,(s,e)=>Show(0));menu.Items.Add("软件使用频率",null,(s,e)=>Show(1));menu.Items.Add("查看变更记录",null,(s,e)=>Show(2));
        menu.Items.Add("立即扫描",null,(s,e)=>Refresh());menu.Items.Add("扫描范围",null,(s,e)=>Show(3));
        toggle=(Forms.ToolStripMenuItem)menu.Items.Add(alerts?"关闭变更提醒":"开启变更提醒",null,(s,e)=>Toggle());
        usageToggle=(Forms.ToolStripMenuItem)menu.Items.Add("",null,(s,e)=>usage.Switch());
        SetUsageMenu();
        menu.Items.Add(new Forms.ToolStripSeparator());menu.Items.Add("退出监控",null,(s,e)=>Quit());
        tray=new Forms.NotifyIcon{Icon=icon,ContextMenuStrip=menu,Text="启动哨兵 · 正在读取",Visible=true};
        tray.MouseClick+=(s,e)=>{if(e.Button==Forms.MouseButtons.Left)Show(-1);};
        tray.BalloonTipClicked+=(s,e)=>Show(2);
        engine=new Engine(Util.Home,(snap,log)=>{if(!stopped&&!app.Dispatcher.HasShutdownStarted)app.Dispatcher.BeginInvoke(new Action(()=>Updated(snap,log)));});
        app.SessionEnding+=(s,e)=>{if(window!=null)window.AllowClose=true;};
        app.DispatcherUnhandledException+=(s,e)=>{Program.Record("界面异常 "+Util.Err(e.Exception));e.Handled=true;};
    }
    public void Begin(bool quiet){engine.Start();if(!quiet)Show(-1);}
    void SetUsageMenu(){
        var v=usage.View;usageToggle.Enabled=v.Available;
        usageToggle.ToolTipText=v.Enabled?"保留已有记录，继续监控启动项。":"仅在本机按日加密保存匹配软件的前台使用次数，保留 30 天。";
        usageToggle.Text=!v.Available?"使用统计不可用":v.Enabled?"暂停使用统计":"开启使用统计";
    }
    void UsageChanged(){
        if(stopped||app.Dispatcher.HasShutdownStarted)return;
        app.Dispatcher.BeginInvoke(new Action(()=>{
            if(stopped)return;SetUsageMenu();
            if(window!=null)window.ApplyUsage(usage.View,true);
        }));
    }
    void Refresh(){engine.Refresh();}
    void Toggle(){
        try{File.WriteAllText(Program.Settings,alerts?"0":"1",Encoding.UTF8);alerts=!alerts;toggle.Text=alerts?"关闭变更提醒":"开启变更提醒";
            if(window!=null){window.Alerts=alerts;window.AlertLabel();}}
        catch{tray.ShowBalloonTip(5000,"启动哨兵","无法保存提醒设置，原设置已保留。",Forms.ToolTipIcon.Warning);}
    }
    public void Show(int page){
        if(stopped)return;
        if(window==null){
            window=new Dashboard(icon,alerts){RequestRefresh=Refresh,SwitchAlerts=Toggle,SwitchUsage=usage.Switch,SetOrdering=usage.Preferences};
            if(page<0&&usage.View.Enabled)page=1;
            window.IsVisibleChanged+=(s,e)=>{if(window!=null&&!window.IsVisible)PruneLater();};
        }
        window.ApplyUsage(usage.View,true);
        if(current!=null)window.Display(current);if(page>=0)window.Navigate(page);
        if(!window.IsVisible)window.Show();
        if(window.WindowState==WindowState.Minimized)window.WindowState=WindowState.Normal;
        window.Activate();
    }
    void PruneLater(){
        var timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(35)};timer.Tick+=(s,a)=>{
            timer.Stop();if(window!=null&&!window.IsVisible){var old=window;window=null;old.AllowClose=true;old.Close();}
        };timer.Start();
    }
    internal static string Notification(List<Change> log){
        if(log.Count==0)return "";
        var many=log.GroupBy(c=>c.Kind).Select(g=>g.Key+" "+g.Count()+" 项");
        if(log.Count!=1)return Util.Clip(String.Join("，",many),140);
        var change=log[0];var row=change.Row();
        string fields=row.TaskRules==null?"":change.Fields;
        return Util.Clip(Util.Join(change.Kind,Util.Clip(row.Name,45),row.Source,fields),145);
    }
    void Updated(Snapshot snap,List<Change> log){
        if(stopped)return;
        if(snap.Problem!=""){
            tray.Text="启动哨兵 · 读取异常，正在重试";summary.Text="读取异常，正在重试";
            if(window!=null&&window.IsVisible)window.Display(snap);
            if(current==null||current.Problem=="")tray.ShowBalloonTip(5000,"启动哨兵",snap.Problem,Forms.ToolTipIcon.Warning);
            Program.Record(snap.Problem);current=snap;logged=false;return;
        }
        current=snap;usage.Bind(snap);
        var count=snap.Items.Count;
        summary.Text=count+" 个入口  ·  "+snap.LastScan.ToString("HH:mm:ss")+" 已扫描";
        tray.Text="启动哨兵 · "+count+" 个入口 · "+snap.LastScan.ToString("HH:mm:ss");
        if(window!=null&&window.IsVisible){window.ApplyUsage(usage.View,false);window.Display(snap);}
        if(alerts&&log.Count>0)tray.ShowBalloonTip(6000,"启动配置有变化",Notification(log)+"\n点击查看变更记录",Forms.ToolTipIcon.Info);
        if(!logged||snap.Reason=="手动复核"||snap.Reason=="定期复核"&&snap.LastFull==snap.LastScan.ToString("yyyy-MM-dd HH:mm:ss")){
            string counts=String.Join("\r\n",snap.Reports.Select(r=>r.Source+"  "+r.Count+"  "+r.Timing+"  "+r.Issue));
            string states=String.Join("  ",snap.Items.GroupBy(e=>e.Stale?"待复核":e.State).Select(g=>g.Key+" "+g.Count()));
            Program.Record("启动哨兵 "+Portable.Version+"   PID "+Process.GetCurrentProcess().Id+"\r\n管理员 "+Util.Elevated()+"   完整性 "+LeastPrivilege.Integrity()+"\r\n上次完整扫描 "+snap.LastFull+"   "+count+" 个入口   "+snap.Log.Count+" 条变更   "+snap.Duration+" ms\r\n"+states+"\r\n使用统计 "+(usage.View.Enabled?"已开启":"未开启")+"   "+usage.View.Days+" 天   "+usage.View.Sort+"   "+usage.View.Trouble+"\r\n"+counts);
            logged=true;
        }
    }
    void Quit(){
        stopped=true;tray.Visible=false;if(window!=null){window.AllowClose=true;window.Close();}app.Shutdown();
    }
    public void Dispose(){
        stopped=true;usage.Dispose();engine.Dispose();tray.Visible=false;tray.Dispose();menu.Dispose();icon.Dispose();Program.Record("托盘监控已退出");
    }
}
}
