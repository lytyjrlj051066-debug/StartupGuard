using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Threading;
using System.Collections.Generic;

namespace StartupGuard {
    internal class Tester {
        static int n;
        static void Check(bool ok, string name) {
            if (!ok) throw new Exception("FAILED " + name);
            Console.WriteLine("OK " + (++n) + " " + name);
        }
        static bool Fails(Action task) {
            try { task(); return false; }
            catch (UnauthorizedAccessException) { return true; }
            catch (IOException) { return true; }
            catch (ArgumentException) { return true; }
        }
        static void Directories() {
            string parent = Path.GetFullPath(@"tests\便携 目录\Local");
            string home = Portable.Resolve(parent);
            Check(home == Path.Combine(parent, "Data"), "Chinese characters and spaces");
            Check(Util.Home == Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Data"), "anchored to executable");
            Check(Fails(()=>Portable.Resolve("relative")), "reject ambiguous path");
            foreach (var drive in new[]{"C","D","E","Z"}) {
                var absolute = drive + @":\示例 应用\启动哨兵";
                Check(Portable.Resolve(absolute + "\\") == absolute + @"\Data","drive-independent path resolution " + drive);
            }
            string instance = Portable.Instance(home);
            Check(instance == Portable.Instance(home.ToLowerInvariant()), "case insensitive instance");
            Check(instance != Portable.Instance(Portable.Resolve(parent+" 2")), "independent copies");
            using (var first = new Mutex(true,instance)) {
                bool created;
                using (var other = new Mutex(false,instance,out created)) {
                    Check(!created,"same directory joins existing session");
                }
                first.ReleaseMutex();
            }
            Portable.Prepare(home);
            Portable.Prepare(home);
            Check(Directory.Exists(home) && !Directory.EnumerateFileSystemEntries(home).Any(),"probe leaves no data");
            var status = Path.Combine(home, "notifications.txt");
            File.WriteAllText(status, "0");
            File.SetAttributes(status,FileAttributes.ReadOnly);
            try {
                Check(Fails(()=>Portable.Prepare(home)) && File.ReadAllText(status)=="0", "existing read-only file unchanged");
            } finally { File.SetAttributes(status, FileAttributes.Normal); }
            var taken = Portable.Resolve(parent+" 3");
            Directory.CreateDirectory(Path.GetDirectoryName(taken));
            File.WriteAllText(taken, "untouched");
            Check(Fails(()=>Portable.Prepare(taken)) && File.ReadAllText(taken)=="untouched","Data occupied by file");
            string archive = Archive.FileFor(home);
            File.WriteAllText(archive,"synthetic damaged database");
            byte[] previous = File.ReadAllBytes(archive);
            Check(Fails(()=>{using(var db=new Archive(home)) { }}) && File.ReadAllBytes(archive).SequenceEqual(previous),
                  "bad history never replaced");
            Check(Portable.Help.Contains("Data") && Portable.Help.Contains("可写"), "writable path guidance");
            string original = Environment.CurrentDirectory;
            try {
                Environment.CurrentDirectory=parent;
                Check(Util.Home == Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Data"),"working directory independent");
            } finally {Environment.CurrentDirectory=original;}
        }
        static void Usage() {
            string home = Portable.Resolve(Path.GetFullPath(@"tests\选择 统计"));
            Portable.Prepare(home);
            var app = Entry.Create(0,"sample","示例",Util.On,"登录时","示例","当前用户",@"C:\Example\sample.exe");
            app.GroupKey="DemoOnly";app.Status="文件存在";
            var snap=new Snapshot {Items=new List<Entry>{app}};
            int reads=0;
            Func<UsageIndex,long,string> sample=(idx,time)=>{Interlocked.Increment(ref reads);return app.GroupKey;};
            var store=new UsageFile(home);
            using (var tracker = new UsageTracker(home,()=>{},sample)) {
                tracker.Bind(snap);Thread.Sleep(1350);
                Check(reads==0&&!tracker.View.Enabled&&!File.Exists(store.PathName),"no foreground polling or usage store by default");
                tracker.Preferences(30,FrequencySort.Low);tracker.Bind(snap);
                Check(reads==0&&!store.Read().Enabled&&store.Read().Daily.Count==0,"sorting does not enable recording");
                tracker.Switch();
                Check(SpinWait.SpinUntil(()=>Volatile.Read(ref reads)>0,3500),"opt-in starts sampling");
                tracker.Switch();
                var data=store.Read();
                Check(!data.Enabled&&data.Days==30&&data.Sort==(int)FrequencySort.Low,"pause keeps preferences");
                Check(data.Daily.Values.All(day=>day.Keys.All(k=>k==Util.Hash("group:"+app.GroupKey))),"only group digests in daily buckets");
            }
            using (var next = new UsageTracker(home,()=>{},sample)) {
                next.Bind(snap);int paused=reads;Thread.Sleep(1250);
                Check(!next.View.Enabled&&reads==paused,"no sampling after reopening paused profile");
            }
            var bad=File.ReadAllBytes(store.PathName);
            bad[bad.Length/2]^=1;
            File.WriteAllBytes(store.PathName,bad);
            using(var broken=new UsageTracker(home,()=>{},sample)){
                broken.Bind(snap);broken.Switch();
                Check(!broken.View.Available&&!broken.View.Enabled&&File.ReadAllBytes(store.PathName).SequenceEqual(bad),"damaged counters preserved");
            }
        }
        static void Icons() {
            var path=Path.GetFullPath(@"src\Guard.ico");
            var entry=Entry.Create(0,"sample","icon",Util.On,"登录时","demo","当前用户",path,path);
            var a=AppIcons.Find(new[]{entry},false);var b=AppIcons.Find(new[]{entry},false);
            Check(a!=null&&a.PixelWidth>0&&a.IsFrozen,"local icon extraction");
            Check(Object.ReferenceEquals(a,b),"icon cache");
            AppIcons.Reset();var c=AppIcons.Find(new[]{entry},false);
            Check(c!=null&&!Object.ReferenceEquals(a,c),"cache invalidation");
            entry.File=Path.Combine(Path.GetDirectoryName(path),"missing.ico");
            Check(AppIcons.Find(new[]{entry},false)==null,"missing image uses category glyph");
            var catalog=new Catalog();catalog.Enrich(entry);
            Check(entry.Status=="目标未找到","missing target label");
        }
        [STAThread]public static int Main(){
            try {Directories();Usage();Icons();Console.WriteLine("PASS "+n);return 0;}
            catch(Exception e){Console.Error.WriteLine(e);return 1;}
        }
    }
}
