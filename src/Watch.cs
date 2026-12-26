using System;
using System.Linq;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using System.Runtime.InteropServices;
using System.Collections.Generic;
using System.IO;
using System.Threading;
namespace StartupGuard {
internal sealed class RegistryPulse:IDisposable{
    [DllImport("advapi32.dll")]static extern int RegNotifyChangeKeyValue(SafeRegistryHandle key,[MarshalAs(UnmanagedType.Bool)]bool subtree,uint filter,SafeWaitHandle signal,[MarshalAs(UnmanagedType.Bool)]bool asyncMode);
    readonly object gate=new object();RegistryKey key;AutoResetEvent signal;RegisteredWaitHandle wait;bool tree;Action pulse;bool done;
    public bool Start(RegistryKey hive,string path,bool subtree,Action emit){
        try{
            key=hive.OpenSubKey(path,RegistryKeyPermissionCheck.ReadSubTree,System.Security.AccessControl.RegistryRights.Notify);
            if(key==null)return false;
            tree=subtree;pulse=emit;signal=new AutoResetEvent(false);
            if(!Arm())return false;
            wait=ThreadPool.RegisterWaitForSingleObject(signal,Hit,null,Timeout.Infinite,false);return true;
        }catch{return false;}
    }
    bool Arm(){return RegNotifyChangeKeyValue(key.Handle,tree,0x10000005,signal.SafeWaitHandle,true)==0;}
    void Hit(object arg,bool timeout){
        lock(gate){if(done)return;try{if(!Arm())Stop();pulse();}catch{Stop();}}
    }
    void Stop(){done=true;if(wait!=null)wait.Unregister(null);if(key!=null)key.Dispose();if(signal!=null)signal.Dispose();}
    public void Dispose(){lock(gate){if(!done)Stop();}}
}
internal sealed class Listeners:IDisposable{
    readonly List<IDisposable> listeners=new List<IDisposable>(); readonly Action<int> changed;
    public int Watched{get;private set;}
    public Listeners(Action<int> signal){changed=signal;}
    void On(RegistryKey hive,string key,int mask,bool tree){
        var watcher=new RegistryPulse();if(watcher.Start(hive,key,tree,()=>changed(mask))){listeners.Add(watcher);Watched|=mask;}else watcher.Dispose();
    }
    public bool AddFolder(string folder,int mask){
        try{
            if(!Util.Local(folder)||!Directory.Exists(folder))return false;
            var fs=new FileSystemWatcher(folder){IncludeSubdirectories=false,NotifyFilter=NotifyFilters.FileName|NotifyFilters.LastWrite|NotifyFilters.Size};
            fs.Created+=(s,e)=>changed(mask);fs.Deleted+=(s,e)=>changed(mask);fs.Changed+=(s,e)=>changed(mask);fs.Renamed+=(s,e)=>changed(mask);fs.Error+=(s,e)=>changed(mask);
            fs.EnableRaisingEvents=true;listeners.Add(fs);Watched|=mask;return true;
        }catch{return false;}
    }
    public void Start(){
        Watched=0;
        foreach(bool cu in new[]{true,false}){
            var h=Sources.Hive(cu);
            foreach(string stem in new[]{Sources.Cv,@"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\"}){
                foreach(string suffix in new[]{"Run","RunOnce","RunOnceEx","RunServices","RunServicesOnce"})On(h,stem+suffix,1,true);
                On(h,stem+@"Shell Extensions\Approved",256,true);
            }
            On(h,Sources.Cv+@"Policies\Explorer\Run",1,true);
            On(h,Sources.Cv+@"Explorer\StartupApproved",3,true);
            On(h,Sources.Cv+@"Group Policy\Scripts",512,true);
            On(h,Sources.Nt+"Winlogon",128,false);
            AddFolder(Sources.StartPath(cu),2);
        }
        On(Registry.LocalMachine,Sources.Services,24,false);
        On(Registry.LocalMachine,Sources.Nt+@"Schedule\TaskCache\Tree",4,true);
        On(Registry.CurrentUser,Sources.Repo+@"Repository\Packages",32,false);
        On(Registry.CurrentUser,Sources.Repo+@"SystemAppData",32,true);
    }
    public void Dispose(){foreach(var x in listeners)try{x.Dispose();}catch{}listeners.Clear();}
}
internal sealed class Engine:IDisposable{
    public const int All=1023;
    readonly object gate=new object();
    readonly Func<int,List<Batch>> scan;readonly Action<Listeners> attach;
    readonly Catalog catalog=new Catalog();
    readonly AutoResetEvent wake=new AutoResetEvent(false);
    readonly string home;readonly Action<Snapshot,List<Change>> callback;
    Thread worker;volatile bool stopping;int pending;bool manual;DateTime due=DateTime.MaxValue;
    DateTime lastServices=DateTime.MinValue,lastApps=DateTime.MinValue;
    public Engine(string folder,Action<Snapshot,List<Change>> notify):this(folder,notify,new Sources().Scan,w=>w.Start()){}
    internal Engine(string folder,Action<Snapshot,List<Change>> notify,Func<int,List<Batch>> read,Action<Listeners> subscribe){
        home=folder;callback=notify;scan=read;attach=subscribe;
    }
    public void Start(){worker=new Thread(Loop){IsBackground=true,Name="StartupGuard.Reader",Priority=ThreadPriority.BelowNormal};worker.SetApartmentState(ApartmentState.MTA);worker.Start();}
    public void Refresh(){lock(gate){manual=true;wake.Set();}}
    void Pulse(int mask){
        lock(gate){
            if(stopping)return;
            DateTime at=DateTime.UtcNow.AddMilliseconds(720);
            if(mask==24&&at<lastServices.AddSeconds(5))at=lastServices.AddSeconds(5);
            if(mask==32&&at<lastApps.AddSeconds(8))at=lastApps.AddSeconds(8);
            if(at<due)due=at;pending|=mask;wake.Set();
        }
    }
    void Loop(){
        while(!stopping)try{Run();}catch(Exception ex){
            if(stopping)return;
            string msg=ex is System.Security.Cryptography.CryptographicException?"历史无法由当前账户解密，原文件已保留。":("读取或存储失败（"+Util.Err(ex)+"），正在重试。");
            callback(new Snapshot{Problem=msg},new List<Change>());wake.WaitOne(15000);
        }
    }
    void Run(){
        using(var archive=new Archive(home))using(var watch=new Listeners(Pulse)){
            var rows=new Dictionary<string,Entry>();var log=new List<Change>();var coverage=new SortedDictionary<int,Coverage>();
            var seen=archive.Load(rows,log);attach(watch);
            DateTime nextFull=DateTime.MinValue,check=DateTime.MinValue,nextWatch=DateTime.UtcNow.AddMinutes(10);
            string lastFull="";bool initial=true;
            while(!stopping){
                int mask=0,timeout=0;string why="";
                lock(gate){
                    var now=DateTime.UtcNow;
                    if(initial||manual||now>=nextFull){
                        mask=All;why=initial?"启动时比对":manual?"手动复核":"定期复核";manual=false;pending=0;due=DateTime.MaxValue;
                        nextFull=now.AddSeconds(120);check=now.AddSeconds(30);
                    }else if(now>=check){
                        mask=63|pending;why="定期复核";check=now.AddSeconds(30);pending=0;due=DateTime.MaxValue;
                    }else if(pending!=0&&now>=due){
                        mask=pending;why="变化通知";pending=0;due=DateTime.MaxValue;
                    }else timeout=(int)Math.Max(1,Math.Min(30000,(new[]{check,nextFull,due}.Min()-now).TotalMilliseconds+1));
                }
                if(mask==0){wake.WaitOne(timeout);continue;}
                if(DateTime.UtcNow>=nextWatch){watch.Dispose();attach(watch);nextWatch=DateTime.UtcNow.AddMinutes(10);}
                var timer=System.Diagnostics.Stopwatch.StartNew();var batches=scan(mask);
                if(stopping)return;
                var saved=new List<Entry>();var removed=new List<string>();var all=new List<Change>();var marks=new List<string>();string at=Util.Time();
                foreach(var b in batches){
                    foreach(var e in b.Items.Values){if(stopping)return;if(!e.Dormant)catalog.Enrich(e);}
                    b.Info.Timing=(watch.Watched&(1<<b.Index))!=0?"部分事件 + 复核":"定期复核";
                    var first=!seen.Contains(b.Info.Source);
                    all.AddRange(Delta.Merge(rows,b,first,at,why,removed,saved));
                    coverage[b.Index]=b.Info;
                    if(first&&(!b.KeepAll||b.Items.Count>0))marks.Add(b.Info.Source);
                }
                archive.Save(saved,removed,all,marks);bool firstScan=seen.Count==0;seen.UnionWith(marks);
                if((mask&24)!=0)lastServices=DateTime.UtcNow;if((mask&32)!=0)lastApps=DateTime.UtcNow;
                if(all.Count>0){all.Reverse();log.InsertRange(0,all);if(log.Count>3000)log.RemoveRange(3000,log.Count-3000);}
                if(mask==All)lastFull=Util.Time();
                var snap=new Snapshot{LastScan=DateTime.Now,LastFull=lastFull,Items=rows.Values.Where(e=>!e.Dormant).ToList(),Reports=coverage.Values.ToList(),Log=log.ToList(),First=firstScan,NewCount=all.Count,Reason=why,Duration=(int)timer.ElapsedMilliseconds};
                if(!stopping)callback(snap,all);initial=false;
            }
        }
    }
    public void Dispose(){lock(gate){stopping=true;wake.Set();}if(worker!=null&&worker.Join(1600))wake.Dispose();}
}
}
