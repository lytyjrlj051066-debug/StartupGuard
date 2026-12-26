using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Diagnostics;
using System.Collections.Generic;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Windows.Controls;
using System.Security.Cryptography;
using System.Windows.Interop;
namespace StartupGuard{
class Tester{
 static int count;static string dir;static StreamWriter output;
 static void Assert(bool ok,string what){if(!ok)throw new Exception("FAILED "+what);output.WriteLine("OK "+(++count)+" "+what);}
 static Entry Demo(int n,int type,string name,string company,string target,string status,string when,string argument){
    var e=Entry.Create(type,"fixture-key-"+n,name,status,when,type==0?@"HKCU\Software\Microsoft\Windows\CurrentVersion\Run  /  "+name:@"本机示例  /  "+name,"当前用户","\""+target+"\" "+argument,target,"模拟数据 · 仅用于离屏检查");
    e.Group=e.Product=name.Split(' ')[0];e.GroupKey="product:"+e.Group;e.Status="文件存在";e.Company=company;e.Version="1.2.3";e.First=DateTime.Now.AddDays(-7).ToString("yyyy-MM-dd HH:mm:ss");e.Changed=e.First;return e;
 }
 static Snapshot Data(){
    var s=new Snapshot{LastScan=DateTime.Now,LastFull=Util.Time(),Duration=428,Reason="手动复核"};
    string[] names={"云盘同步","桌面工具箱","屏幕色彩助手","音频控制中心","设计协作","星图输入法","打印管理器","笔记助手","会议工具","窗口管理器","配色工具","设备连接","项目助手","搜索服务","云盘同步 更新助手","云盘同步 后台服务","笔记助手 更新","设备连接 代理","设备连接 协同服务","设备连接 检查更新"};
    for(int n=0;n<names.Length;n++)s.Items.Add(Demo(n,n<5?0:n%10,names[n],"示例科技有限公司",@"D:\Applications\Example\Cloud\CloudClient"+n+".exe",new[]{Util.On,Util.On,Util.Disabled,Util.On,Util.Conditional}[n%5],n<6?"登录时":n%2==0?"事件触发":"延迟启动","--background"));
    for(int i=0;i<10;i++)s.Reports.Add(new Coverage{Source=Util.Sources[i],Timing="部分事件 + 复核",Last=Util.Time(),Note="当前用户与计算机范围的启动目录和登录配置。",Count=s.Items.Count(e=>e.Source==Util.Sources[i]),Partial=i==2,Issue=i==2?"普通权限只显示有权访问的任务":""});
    var a=s.Items[0];var old=a.Copy();old.State=Util.Disabled;
    for(int i=0;i<7;i++)s.Log.Add(new Change{Seq=20-i,Kind=new[]{"重新启用","新增","变更","移除","已禁用"}[i%5],Before=i%5==1?null:old,After=i%5==3?null:s.Items[i],At=Util.Time(),Reason="变化通知",Fields=i==0?"已禁用 → 已启用":"配置发生变化"});
    return s;
 }
 static void Frame(Dashboard win,int width,int height,string file){
    var target=win.Root;target.Measure(new Size(width,height));target.Arrange(new Rect(0,0,width,height));target.UpdateLayout();
    var frame=new DispatcherFrame();Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(()=>frame.Continue=false));Dispatcher.PushFrame(frame);target.UpdateLayout();
    var bmp=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);bmp.Render(target);
    var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bmp));using(var f=File.Create(Path.Combine(dir,file+".png")))encoder.Save(f);
    Assert(target.ActualWidth==width&&target.ActualHeight==height,"offscreen "+file);
 }
 static void Ui(){
    using(var icon=new System.Drawing.Icon(Path.Combine(dir,@"..\..\src\Guard.ico"),64,64)){
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        var w=new Dashboard(icon,true);var s=Data();w.Display(s);w.Content=null;
        w.Navigate(0);Frame(w,1290,805,"main");Assert(w.Count==20,"list count");
        w.TestFilter("云盘同步","","");Assert(w.Count==3,"search");
        w.TestFilter("",Util.Sources[0],Util.Disabled);Assert(w.Count==1,"intersection filters");
        w.Navigate(1);Assert(w.Count==14,"grouping");Frame(w,1180,730,"groups");
        w.Navigate(2);Assert(w.Count==7,"history");Frame(w,1050,655,"events");
        w.Navigate(3);w.Pick(2);Assert(w.Count==10,"coverage");Frame(w,1190,705,"coverage");
        w.Navigate(0);Frame(w,990,630,"compact");w.SelectEntry(s.Items[1].Id);
        w.Navigate(2);s.Log.Clear();w.Display(s);Frame(w,1200,740,"empty");Assert(w.Count==0,"empty history");
        w.AllowClose=true;w.Close();app.Shutdown();
    }
 }
 static void Full(){
    var area=Path.Combine(dir,"fixture"+DateTime.Now.Ticks);var folder=Path.Combine(area,"files");Directory.CreateDirectory(folder);
    var testfile=Path.Combine(folder,"benign.txt");var ready=new AutoResetEvent(false);
    Snapshot recent=null;List<Change> log=null;
    Func<Engine> start=()=>new Engine(area,(snap,changes)=>{recent=snap;log=changes;ready.Set();},
        mask=>{var b=new Batch(1,"");Sources.Folder(b,folder,true,false);return new List<Batch>{b};},w=>w.AddFolder(folder,2));
    using(var m=start()){
        m.Start();Assert(ready.WaitOne(6000)&&recent.First&&recent.Problem==""&&recent.Log.Count==0,"engine silent first baseline");
        var sw=Stopwatch.StartNew();File.WriteAllText(testfile,"fixture");
        Assert(ready.WaitOne(5000)&&log.Count==1&&log[0].Kind=="新增"&&recent.Items.Count==1&&Host.Notification(log).Contains("benign"),"watcher to notification "+sw.ElapsedMilliseconds+"ms");
        m.Refresh();Assert(ready.WaitOne(5000)&&log.Count==0&&recent.Log.Count==1,"manual rescan no duplicate");
    }
    File.Delete(testfile);
    using(var m=start()){
        m.Start();Assert(ready.WaitOne(6000)&&log.Count==1&&log[0].Kind=="移除"&&recent.Log.Count==2&&recent.Items.Count==0,"offline change after engine restart");
        File.WriteAllText(testfile,"fixture");Assert(ready.WaitOne(5000)&&log.Count==1&&log[0].Kind=="新增","recreated entry");
        File.Delete(testfile);Assert(ready.WaitOne(5000)&&log.Count==1&&log[0].Kind=="移除"&&recent.Log.Count==4,"live removal and history");
    }
    ready.Dispose();
    var inv=new Dictionary<string,Entry>();var saved=new List<Entry>();var gone=new List<string>();
    var b0=new Batch(3,"");var manual=Entry.Create(3,"example","service","手动","普通手动服务","demo","计算机","","");manual.Dormant=true;b0.Add(manual);
    Assert(Delta.Merge(inv,b0,false,Util.Time(),"单测",gone,saved).Count==0&&b0.Info.Count==0,"manual-only service not listed");
    var b1=new Batch(3,"");var auto=Entry.Create(3,"example","service",Util.On,"自动 · 延迟","demo","计算机","example.exe");b1.Add(auto);
    var list=Delta.Merge(inv,b1,false,Util.Time(),"单测",gone,saved);
    Assert(list.Count==1&&list[0].Kind=="变更"&&list[0].Fields.Contains("手动")&&!list[0].Fields.Contains("路径"),"manual to auto is a mode change");
    var back=Delta.Merge(inv,b0,false,Util.Time(),"单测",gone,saved);Assert(back.Count==1&&back[0].Kind=="变更","auto to manual is a mode change");
 }
 static void Unit(){
    string now=Util.Time();
    var e=Demo(1,0,"示例一","示例公司",@"D:\Test\example.exe",Util.On,"登录时",@"--token abc123 --password=""x y""");
    Assert(!e.Command.Contains("abc123")&&!e.Command.Contains("x y"),"redact passwords and tokens");
    Assert(!Util.Safe("https://demo.test/path?apikey=12345").Contains("12345"),"redact urls");
    Assert(!Util.Local(@"\\server\file.exe")&&!Util.Local(@"C:\dir\file.exe:alt")&&!Util.Local("app.exe"),"remote paths and ambiguous paths blocked");
    Assert(Util.Target(@"C:\Program Files\Demo App\app.exe --arg")==@"C:\Program Files\Demo App\app.exe","unquoted spaced path");
    Assert(Util.Target(@"\SystemRoot\System32\drivers\test.sys")==Path.Combine(Util.Win,@"System32\drivers\test.sys"),"system root path");
    Assert(Sources.Flag(BitConverter.GetBytes(3))==Util.Disabled&&Sources.Flag(BitConverter.GetBytes(4))==Util.Unknown&&Sources.Flag(BitConverter.GetBytes(2))==Util.On,"startup approval states");
    string xml="<Task><Triggers><BootTrigger><Delay>PT15S</Delay></BootTrigger><LogonTrigger><Enabled>false</Enabled></LogonTrigger></Triggers><Actions><Exec><Command>C:\\App.exe</Command><Arguments>--arg</Arguments></Exec></Actions></Task>";
    var task=Sources.ParseTask(@"\Demo",xml);Assert(task.When.Contains("15 秒")&&task.State==Util.On&&task.File==@"C:\App.exe","task boot and login triggers");
    Assert(Sources.ParseTask(@"\Demo",xml.Replace("BootTrigger","EventTrigger")).State==Util.Conditional,"conditional task");
    Assert(Sources.ParseTask(@"\Demo",xml.Replace("BootTrigger","TimeTrigger").Replace("LogonTrigger","DailyTrigger"))==null,"calendar only excluded");
    Assert(Sources.ParseTask(@"\Demo",xml.Replace("<Actions>","<Settings><Enabled>false</Enabled></Settings><Actions>")).State==Util.Disabled,"disabled task");
    var inventory=new Dictionary<string,Entry>();var add=new List<Entry>();var remove=new List<string>();
    var b=new Batch(0,"");b.Add(e);Assert(Delta.Merge(inventory,b,true,now,"测试",remove,add).Count==0,"first baseline silent");
    Assert(Delta.Merge(inventory,b,false,now,"测试",remove,add).Count==0,"idempotent");
    var none=new Batch(0,"");none.Warn("模拟拒绝访问");Assert(Delta.Merge(inventory,none,false,now,"测试",remove,add).Count==0&&inventory[e.Id].Stale,"denied read preserves last snapshot");
    Assert(Delta.Merge(inventory,b,false,now,"测试",remove,add).Count==0&&!inventory[e.Id].Stale,"recovery without false changes");
    List<Change> records=new List<Change>();
    for(int i=0;i<6;i++){
        var changed=Demo(1,0,"示例一","示例公司",i<3?@"D:\Test\example.exe":@"D:\Test\other.exe",i==0?Util.Disabled:Util.On,"登录时",i<2?@"--token abc123 --password=""x y""":"--mode new");
        var part=new Batch(0,"");if(i!=4)part.Add(changed);
        var updates=Delta.Merge(inventory,part,false,now,"测试",remove,add);
        string expected=new[]{"已禁用","重新启用","变更","变更","移除","新增"}[i];Assert(updates.Count==1&&updates[0].Kind==expected,"event "+expected);
        if(i==2)Assert(updates[0].Fields.Contains("参数"),"arguments");if(i==3)Assert(updates[0].Fields.Contains("路径"),"path");
        records.AddRange(updates);
    }
    Assert(Host.Notification(records).Contains("重新启用")&&Host.Notification(new List<Change>())=="","notification summary and baseline suppression");
    var path=Path.Combine(dir,"db"+DateTime.Now.Ticks);using(var db=new Archive(path))db.Save(inventory.Values.ToList(),new List<string>(),records,new[]{b.Info.Source});
    using(var db=new Archive(path)){var items=new Dictionary<string,Entry>();var log=new List<Change>();var known=db.Load(items,log);
        Assert(items.Count==1&&known.Contains(b.Info.Source)&&log.Count==6&&log[0].Kind=="新增","encrypted database restart roundtrip");
    }
    var raw=File.ReadAllBytes(Archive.FileFor(path));Assert(!Encoding.UTF8.GetString(raw).Contains("example.exe")&&!Encoding.Unicode.GetString(raw).Contains("example.exe"),"no plaintext commands in SQLite");
    string watchpath=Path.Combine(dir,"testfolder");Directory.CreateDirectory(watchpath);
    string fake=Path.Combine(watchpath,"sample.txt");
    using(var hit=new AutoResetEvent(false))using(var watcher=new Listeners(n=>hit.Set())){
        Assert(watcher.AddFolder(watchpath,2),"file watcher initialized");
        var clock=Stopwatch.StartNew();File.WriteAllText(fake,"fixture");Assert(hit.WaitOne(2600),"create event "+clock.ElapsedMilliseconds+"ms");
        var f=new Batch(1,"");Sources.Folder(f,watchpath,true,false);Assert(f.Items.Count==1,"test folder enumeration");
        Thread.Sleep(150);hit.Reset();string second=Path.Combine(watchpath,"changed.txt");File.Move(fake,second);Assert(hit.WaitOne(2600),"rename event");
        Thread.Sleep(150);hit.Reset();File.Delete(second);Assert(hit.WaitOne(2600),"delete event");
    }
    var result=Trust.Verify(Path.Combine(Util.Sys,"notepad.exe"));output.WriteLine("Trust: "+result);
    Assert(!result.Contains("不可用"),"offline signature call");
 }
 [STAThread]public static int Main(string[] args){
    dir=Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,@"..\tests\checks"));Directory.CreateDirectory(dir);
    using(output=new StreamWriter(Path.Combine(dir,"tests.txt"),false,Encoding.UTF8)){output.AutoFlush=true;
       try{Unit();Full();Ui();output.WriteLine("PASS "+count);return 0;}catch(Exception e){output.WriteLine(e);return 1;}}
 }
}
}
