using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using System.Threading;
namespace StartupGuard {
class Tester{
 static int nr;
 static void Check(bool yes,string message){if(!yes)throw new Exception("FAILED "+message);Console.WriteLine("OK "+(++nr)+" "+message);}
 static Entry App(int source,string name,string exe,string group,string status="文件存在"){
    var r=Entry.Create(source,"key:"+name+source,name,Util.On,"登录时","test location","当前用户",exe,exe);
    r.Product=name;r.Company="Mock company";r.Status=status;r.GroupKey=group;r.Group=name;return r;
 }
 static string Tick(UsageClock c,string id,long start,int span){
    string result=null;for(long ms=start;ms<=start+span;ms+=1000)result=c.Step(id,ms)??result;return result;
 }
 static void Session(){
    var c=new UsageClock();Check(Tick(c,"one",0,9000)==null,"no count at 9 s");
    Check(c.Step("one",10000)=="one","first count at 10 s");
    Check(Tick(c,"one",11000,1000000)==null,"continued focus counts once");
    Check(Tick(c,null,1012000,5000)==null,"nonmatching software ignored");
    Check(Tick(c,"one",1018000,12000)==null,"short return ignored");
    Check(Tick(c,"two",1031000,10000)=="two","another group credited once");
    Check(Tick(c,"one",1329000,11000)==null,"299 seconds away no duplicate");
    c.Step(null,1341000);Check(Tick(c,"one",1640000,10000)=="one","300 seconds away counted again");
    var other=new UsageClock();Tick(other,"A",0,9000);other.Step(null,9700);Check(other.Step("A",11000)==null&&Tick(other,"A",12000,8000)==null,"interrupted dwell cannot combine");
    other.Interrupt();Check(Tick(other,"A",26000,9000)==null,"session lock reset");
    Check(other.Step("A",1010000)==null,"sleep gap does not count");
 }
 static void Mapping(){
    var e=App(0,"work",@"C:\Suite\Main.exe","a");
    var set=new[]{e,App(1,"work",@"C:\Suite\Tray.exe","a"),App(5,"store",@"C:\WindowsApps\App\app.exe","b"),
      App(3,"service",@"C:\Other\Svc.exe","c"),App(4,"driver",@"C:\Other\Driver.sys","d"),App(0,"shell",@"C:\Windows\System32\powershell.exe","e"),
      App(2,"updater",@"D:\Test\Updater.exe","f"),App(0,"absent",@"D:\Test\missing.exe","g","目标未找到")};
    set[2].Detail="Demo.Package_abcdefghijklm · 任务 ID  Test";
    var lookup=new UsageIndex(set);
    Check(lookup.Keys.Count==2,"no data for services, shared hosts, drivers, updaters, missing");
    Check(lookup.Locate(@"c:\suite\main.EXE",null,null)=="a"&&lookup.Locate(@"C:\Suite\Tray.exe",null,null)=="a","multiple paths grouped");
    Check(lookup.Locate("", "Demo.Package_abcdefghijklm",null)=="b","package identity");
    Check(lookup.Locate(@"C:\Other\Main.exe",null,null)==null,"identical basename does not qualify");
    Check(lookup.Locate(@"C:\Suite\Alt.exe",null,path=>"work|Mock company")=="a","same product and company");
    var ambiguous=new UsageIndex(new[]{e,App(1,"copy",e.File,"another")});
    Check(ambiguous.Keys.Count==0&&ambiguous.Locate(e.File,null,null)==null,"conflicting path rejected");
    var ext=App(8,"DrawingTool",@"C:\Suite\Handlers.dll","product:Example");
    var more=new UsageIndex(new[]{ext});var book=new UsageBook(new UsageData{Enabled=true});
    var stamp=DateTime.Today;book.Reindex(more.Keys,stamp,more.ProductOnly);
    Check(!book.Summary(stamp).Count(ext.GroupKey,7).HasValue,"extension alone is not a measured zero");
    Check(more.Locate(@"C:\Suite\CAD.exe",null,p=>"DrawingTool|Other company")==null,"reject wrong publisher");
    var linked=more.Locate(@"C:\Suite\CAD.exe",null,p=>"DrawingTool|Mock company");
    Check(linked==ext.GroupKey,"unique product and publisher matched");
    for(int t=0;t<=10000;t+=1000)book.Sample(linked,t,stamp);
    book.Reindex(more.Keys,stamp,more.ProductOnly);
    Check(book.Summary(stamp).Count(ext.GroupKey,7)==1,"linked GUI counted after 10s & retained after rescan");
 }
 static void Days(){
    var day=new DateTime(2026,1,3);
    var data=new UsageData{Enabled=true};var book=new UsageBook(data);
    book.Reindex(new[]{"a","b","c","zero"},day.AddDays(-30));
    var adds=new Dictionary<int,int>{{0,1},{6,2},{7,4},{29,8},{30,16}};
    foreach(var p in adds){
        var d=day.AddDays(-p.Key);book.Rollover(d);
        var row=new Dictionary<string,int>();row[Util.Hash("group:a")]=p.Value;row[Util.Hash("group:b")]=p.Key==0?2:0;
        row[Util.Hash("group:c")]=p.Key==0?7:0;row[Util.Hash("group:zero")]=0;data.Daily[d.ToString("yyyyMMdd")]=row;
    }
    book.Rollover(day);
    var sums=book.Summary(day);
    Check(sums.Count("a",7)==3,"week includes day 6, excludes day 7");
    Check(sums.Count("a",30)==15&&data.Daily.Count==4,"month includes day 29, expires day 30 across year boundary");
    Check(sums.Count("zero",7)==0&&sums.Count("missing",7)==null,"measured zero differs from no data");
    var g=new[]{"missing","c","b","a","zero"}.Select(k=>App(0,k,@"D:\Mock\"+k+".exe",k)).GroupBy(e=>e.GroupKey).ToList();
    string high=string.Join(",",Dashboard.Ordered(g,sums,true).Select(x=>x.Key));
    Check(high=="c,a,b,zero,missing","7 day descending + null last");
    sums.Sort=FrequencySort.Low;
    Check(string.Join(",",Dashboard.Ordered(g,sums,true).Select(x=>x.Key))=="zero,b,a,c,missing","7 day ascending + null last");
    sums.Days=30;Check(string.Join(",",Dashboard.Ordered(g,sums,true).Select(x=>x.Key))=="zero,b,c,a,missing","30 day ascending");
    sums.Sort=FrequencySort.High;Check(string.Join(",",Dashboard.Ordered(g,sums,true).Select(x=>x.Key))=="a,c,b,zero,missing","30 day descending");
    sums.Sort=FrequencySort.Original;Check(string.Join(",",Dashboard.Ordered(g,sums,false).Select(x=>x.Key))=="a,b,c,missing,zero","restore previous ordering");
    var midnight=new UsageBook(new UsageData{Enabled=true});midnight.Reindex(new[]{"key"},day);
    for(int i=0;i<40;i++){var d=i<18?day:day.AddDays(1);midnight.Rollover(d);midnight.Sample("key",1000*i,d);}
    Check(midnight.Summary(day.AddDays(1)).Count("key",7)==1,"continuous use across midnight counted once");
    var encrypted=new UsageFile(Path.Combine("tests","crypto"+DateTime.Now.Ticks));encrypted.Write(data);data.Enabled=false;encrypted.Write(data);
    var read=encrypted.Read();Check(read.Daily.Count==4&&!read.Enabled,"encrypted save and atomic replace");
    Check(!Encoding.UTF8.GetString(File.ReadAllBytes(encrypted.PathName)).Contains("20260103"),"no plaintext dates in ciphertext");
    Check(!File.Exists(encrypted.PathName+".tmp"),"atomic save leaves no temporary file");
 }
 static void RealTimer(){
    string dir=Path.GetFullPath(@"tests\usage"+DateTime.Now.Ticks);
    var snap=new Snapshot{Items=new List<Entry>{App(0,"Fake",@"D:\Fake\fake.exe","eligible")}};
    int polls=0;int pushes=0;
    using(var tracker=new UsageTracker(dir,()=>Interlocked.Increment(ref pushes),(idx,t)=>{Interlocked.Increment(ref polls);return "eligible";})){
        tracker.Bind(snap);Check(!tracker.View.Enabled&&polls==0,"initially disabled");tracker.Switch();Check(tracker.View.Enabled&&tracker.View.Days==7&&tracker.View.Sort==FrequencySort.High,"first run consent and requested defaults");
        Check(tracker.View.Count("eligible",7)==0,"fresh daily count is zero");
        var sw=Stopwatch.StartNew();while(sw.ElapsedMilliseconds<16000&&tracker.View.Count("eligible",7)<1)Thread.Sleep(60);
        Check(tracker.View.Count("eligible",7)==1&&sw.ElapsedMilliseconds>=9950,"live synthetic dwell "+sw.ElapsedMilliseconds+" ms");
        tracker.Switch();int after=polls;Thread.Sleep(1600);
        Check(polls==after&&tracker.View.Count("eligible",7)==1,"no sampling when paused");
        tracker.Preferences(30,FrequencySort.Low);
    }
    using(var tracker=new UsageTracker(dir,()=>{},(idx,t)=>{Interlocked.Increment(ref polls);return null;})){
        tracker.Bind(snap);Check(!tracker.View.Enabled&&tracker.View.Count("eligible",7)==1,"explicit pause survives restart");
        Check(tracker.View.Days==30&&tracker.View.Sort==FrequencySort.Low,"sorting and period survive restart");
        tracker.Switch();Check(tracker.View.Enabled,"resume");
    }
    string other=Path.GetFullPath(@"tests\clean"+DateTime.Now.Ticks);
    using(var clean=new UsageTracker(other,()=>{},(i,t)=>null)){clean.Bind(snap);Check(!clean.View.Enabled&&!File.Exists(new UsageFile(other).PathName),"no sampling or data without opt-in");}
    Directory.CreateDirectory(other);var f=new UsageFile(other);File.WriteAllText(f.PathName,"dummy");
    using(var bad=new UsageTracker(other,()=>{},(i,t)=>null)){bad.Bind(snap);Check(!bad.View.Available&&!bad.View.Enabled&&File.ReadAllText(f.PathName)=="dummy","unreadable storage fails closed");}
 }
 [STAThread]public static int Main(){try{Session();Mapping();Days();RealTimer();Console.WriteLine("PASS "+nr);return 0;}catch(Exception e){Console.WriteLine(e);return 1;}}
}}

