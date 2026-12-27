using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace StartupGuard {
internal static class Tester {
    static int passed;
    const string Moment="2026-01-15 10:00:00",Prior="2025-10-01 00:00:00";
    const string Root=@"\Examples\离线验证";
    const string Trigger="<LogonTrigger id='demo' test='1'><Delay>PT10S</Delay></LogonTrigger>";
    const string Action1=@"<Exec><Command>C:\Demo\Example.exe</Command><Arguments>--token fictitious-extra</Arguments></Exec>";
    const string Action2=@"<Exec><Command>C:\Demo\Other.exe</Command><Arguments>--silent</Arguments></Exec>";
    static void Check(bool ok,string name){
        if(!ok)throw new InvalidOperationException("FAILED "+name);
        Console.WriteLine("OK "+(++passed)+" "+name);
    }
    static Entry Make(string settings="",string trigger=Trigger,string actions=Action1,string user="Example",string path=Root){
        return Sources.ParseTask(path,"<Task xmlns='http://schemas.microsoft.com/windows/2004/02/mit/task'>"+
            "<Triggers>"+trigger+"</Triggers><Principals><Principal><UserId>"+user+"</UserId></Principal></Principals>"+
            (settings==null?"":"<Settings>"+settings+"</Settings>")+"<Actions>"+actions+"</Actions></Task>");
    }
    static string Field(string name,string value){return "<"+name+">"+value+"</"+name+">";}
    static Change Diff(Entry before,Entry after){return Delta.Compare(before,after,Moment,"模拟复核");}
    static Entry Legacy(string s=""){
        Entry row=Make(s);row.First=row.Changed=Prior;row.Detail="已列出启动与事件条件";row.TaskRules=null;return row;
    }
    static Batch Sample(Entry e){var b=new Batch(2,"仅虚构测试");if(e!=null)b.Add(e);return b;}
    static List<Change> Apply(Dictionary<string,Entry> map,Batch b,List<Entry> saved,bool baseline=false){
        var removed=new List<string>();
        return Delta.Merge(map,b,baseline,Moment,"模拟复核",removed,saved);
    }
    static void Settings(){
        string[] names={"Hidden","DisallowStartIfOnBatteries","StopIfGoingOnBatteries","RunOnlyIfNetworkAvailable",
            "RunOnlyIfIdle","WakeToRun","StartWhenAvailable","AllowStartOnDemand"};
        var defaults=new[]{false,true,true,false,false,false,false,true};
        for(int i=0;i<names.Length;i++){
            string key=names[i],off=defaults[i]?"true":"false",on=defaults[i]?"false":"true";
            var original=Make(null);var now=Make(Field(key,on));
            Check(Diff(original,Make(Field(key,off)))==null,"schema default "+key);
            var change=Diff(original,now);
            Check(change!=null&&change.Kind=="变更"&&change.Fields.Contains(defaults[i]?"由开改为关":"由关改为开"),"isolated "+key);
            Check(change.After.Id==change.Before.Id&&now.TaskRules.Settings[key]==(defaults[i]?"关":"开"),"stable id and value "+key);
            Check(Diff(now,Make(Field(key,defaults[i]?" 0 ":" 1 ")))==null,"numeric equivalent "+key);
            Check(Diff(now,Make(Field(key,on.ToUpperInvariant())))==null,"no duplicate "+key);
        }
        Check(Make(Field("Enabled","0")).State==Util.Disabled,"numeric task disabled");
        Check(Make("",Trigger.Replace("<Delay>","<Enabled>0</Enabled><Delay>")).State==Util.Disabled,"numeric trigger disabled");
        var order=Make("",Trigger.Replace("id='demo' test='1'","test='1' id='demo'").Replace("><",">\n   <"));
        Check(Diff(Make(),order)==null,"indentation and attribute order ignored");
        Check(Diff(Make(),Make("",Trigger.Replace("<Delay>","<!-- demo --><Enabled>true</Enabled><Delay>")))==null,"default trigger enabled");
        Check(Diff(Make(),Make("",Trigger.Replace("PT10S","PT30S"))).Fields=="触发条件","trigger delay");
        Check(Diff(Make(),Make("",Trigger,Action1,"NewAccount")).Fields=="任务账户或权限","principal");
        Check(Diff(Make(),Make("",Trigger,Action1.Replace("extra","value"))).Fields=="启动命令或参数","argument change");
        Check(Diff(Make("",Trigger,Action1+Action2),Make("",Trigger,Action2+Action1))!=null,"execution order preserved");
        Check(Diff(Make(),Make("",Trigger,Action1.Replace("</Exec>","<WorkingDirectory>Other</WorkingDirectory></Exec>"))).Fields=="执行配置","working folder");
        Check(Diff(Make(),Make(Field("Enabled","false"))).Kind=="已禁用","disable");
        Check(Diff(Legacy(Field("Enabled","false")),Make(Field("Hidden","true"))).Kind=="重新启用","real re-enable during upgrade");
        Check(Diff(Legacy(),Make("",Trigger.Replace("PT10S","PT12S"))).Fields=="触发条件","trigger preserved across upgrade");
        Check(Diff(Legacy(),Make("",Trigger,Action2)).Fields=="目标路径","real file edit only during upgrade");
        Check(Diff(Legacy(),Make(Field("Hidden","true")))==null,"first observation silent");
        var next=Make();next.TaskRules.Version=0;
        Check(Diff(next,Make(Field("Hidden","true")))==null,"unrecognized older rules get baseline");
    }
    static Change Recovery(){
        var old=Legacy();var rows=new Dictionary<string,Entry>{{old.Id,old}};var saved=new List<Entry>();
        var log=Apply(rows,Sample(Make()),saved);
        Check(log.Count==0&&saved.Count==1&&saved[0].TaskRules.Version==1,"baseline persisted, no spurious migration event");
        Check(rows[old.Id].First==Prior&&rows[old.Id].Changed==Prior,"old timestamps retained");
        saved.Clear();log=Apply(rows,Sample(Make()),saved);
        Check(saved.Count==0&&log.Count==0,"unchanged scan does not churn archive");
        var unavailable=Sample(null);unavailable.Protected.Add(old.Id);unavailable.Warn("模拟权限不足",false);
        log=Apply(rows,unavailable,saved);
        Check(rows[old.Id].Stale&&log.Count==0&&saved.Count==1,"loss of access preserves task");
        saved.Clear();log=Apply(rows,Sample(Make()),saved);
        Check(!rows[old.Id].Stale&&log.Count==0&&saved.Count==1,"recovery without false added event");
        var invalid=Make(Field("Enabled","not-a-value"));
        Check(invalid.State==Util.Unknown&&invalid.Stale,"malformed enable state is unknown");
        log=Apply(rows,Sample(invalid),saved);
        Check(log.Count==0&&rows[old.Id].State==Util.On&&rows[old.Id].Stale,"known state retained for pending task");
        var pending=Make(Field("Hidden","unknown"));
        Check(pending.Detail.Contains("隐藏任务 待复核"),"unknown value displayed");
        log=Apply(rows,Sample(pending),saved);
        Check(log.Count==0&&rows[old.Id].TaskRules.Settings["Hidden"]=="关","unknown value retained for comparison only");
        Check(!rows[old.Id].Detail.Contains("隐藏任务 关"),"unknown not presented as false");
        var folder=Path.GetFullPath(@"tests\conditions\history");
        using(var db=new Archive(folder)){
            db.Save(rows.Values.ToList(),new List<string>(),log,new[]{old.Source});
        }
        rows.Clear();log.Clear();
        using(var db=new Archive(folder)){
            var known=db.Load(rows,log);
            Check(known.Contains(old.Source)&&rows[old.Id].TaskRules.Pending.Contains("Hidden")&&log.Count==0,"pending settings roundtrip");
        }
        var multi=Field("Hidden","1")+Field("DisallowStartIfOnBatteries","0")+Field("RunOnlyIfNetworkAvailable","1");
        saved.Clear();log=Apply(rows,Sample(Make(multi)),saved);
        Check(log.Count==1&&saved.Count==1,"three fields one event");
        var change=log.Single();
        Check(change.Fields=="隐藏任务由关改为开、电池供电时禁止启动由开改为关、仅联网时运行由关改为开","field names and before/after");
        Check(change.After.Detail.Contains("仅联网时运行 开")&&change.After.Detail.Contains("电池供电时禁止启动 关"),"detail values match event");
        string message=Host.Notification(log);
        Check(message.Contains(change.Fields)&&!message.Contains("fictitious")&&!message.Contains("Example.exe"),"notification includes fields only");
        Check(!change.After.Command.Contains("fictitious"),"masked arguments");
        using(var db=new Archive(folder)){
            db.Save(saved,new List<string>(),log,new string[0]);
        }
        rows.Clear();log.Clear();saved.Clear();
        using(var db=new Archive(folder))db.Load(rows,log);
        Check(log.Count==1&&log[0].Fields==change.Fields&&log[0].Seq>0,"one persisted change after restart");
        Check(Apply(rows,Sample(Make(multi)),saved).Count==0&&saved.Count==0,"no repeated alert after restart");
        var two=Field("RunOnlyIfNetworkAvailable","false")+Field("DisallowStartIfOnBatteries","true")+Field("Hidden","true");
        log=Apply(rows,Sample(Make(two)),saved);
        Check(log.Count==1&&log[0].Fields.Split('、').Length==2,"network and battery coalesced");
        var missing=Sample(null);missing.Warn("模拟目录读取中断");
        Check(Apply(rows,missing,saved).Count==0&&rows.Count==1,"whole source unavailable");
        Check(Apply(rows,Sample(Make(two)),saved).Count==0,"whole source restored");
        Check(Apply(rows,Sample(null),saved).Single().Kind=="移除","confirmed removal");
        Check(Apply(rows,Sample(Make(multi)),saved).Single().Kind=="新增","confirmed addition");
        return change;
    }
    static void Render(Change change){
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        using(var icon=new System.Drawing.Icon(@"src\Guard.ico",64,64)){
            var w=new Dashboard(icon,true);var s=new Snapshot{LastScan=DateTime.Now,LastFull=Moment};
            s.Items.Add(change.After);s.Log.Add(change);w.Display(s);w.Content=null;
            foreach(var mode in new[]{0,2}){
                w.Navigate(mode);if(mode==0)w.SelectEntry(change.After.Id);else w.Pick(0);
                var root=w.Root;root.Measure(new Size(1230,790));root.Arrange(new Rect(0,0,1230,790));root.UpdateLayout();
                var f=new DispatcherFrame();Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(()=>f.Continue=false));
                Dispatcher.PushFrame(f);root.UpdateLayout();
                var bitmap=new RenderTargetBitmap(1230,790,96,96,PixelFormats.Pbgra32);bitmap.Render(root);
                var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using(var file=File.Create(@"tests\conditions\"+(mode==0?"inventory":"history")+".png"))encoder.Save(file);
                Check(w.Count==1&&root.ActualWidth==1230,"offscreen task "+mode);
            }
            w.AllowClose=true;w.Close();
        }
        app.Shutdown();
    }
    static void Damaged(){
        // Only the test DB is populated. A malformed persisted payload must stop the load.
        string dir=Path.GetFullPath(@"tests\conditions\damaged");
        using(var db=new Archive(dir)){
            var exec=typeof(Archive).GetMethod("Exec",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance);
            exec.Invoke(db,new object[]{"INSERT INTO inventory(id,payload) VALUES (?,?)",new[]{"fixture","bm90LXZhbGlk"}});
        }
        var p=Archive.FileFor(dir);var bytes=File.ReadAllBytes(p);bool failed=false;
        try{
            using(var db=new Archive(dir))db.Load(new Dictionary<string,Entry>(),new List<Change>());
        }catch(System.Security.Cryptography.CryptographicException){failed=true;}
        Check(failed,"invalid synthetic encrypted payload stops load");
        Check(bytes.SequenceEqual(File.ReadAllBytes(p)),"unreadable history kept byte for byte");
        string file=Path.Combine(dir,"notifications.txt");
        File.WriteAllText(file,"0");Portable.Prepare(dir);
        Check(File.ReadAllText(file)=="0","portable preflight retains reminder preference");
    }
    [STAThread]public static int Main(){
        try{
            Settings();Damaged();Render(Recovery());Console.WriteLine("PASS "+passed);return 0;
        }catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }
}
}
