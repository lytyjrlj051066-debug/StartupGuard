using System;
using System.Diagnostics;
using System.Linq;
using System.IO;
using System.Threading;
using Microsoft.Win32;
namespace StartupGuard {
internal sealed class UsageTracker:IDisposable {
    readonly object gate=new object();
    readonly UsageFile storage;readonly Action changed;readonly ActiveApp current=new ActiveApp();
    readonly Stopwatch clock=Stopwatch.StartNew();
    readonly Func<UsageIndex,long,string> sample;
    UsageBook book;UsageIndex index;
    UsageView view=new UsageView();
    Timer timer;DateTime day=DateTime.MinValue;
    bool closed,locked,subscribed,dirty,reading;int revision;
    public UsageView View{get{lock(gate)return view;}}
    public UsageTracker(string home,Action update,Func<UsageIndex,long,string> testSource=null){
        storage=new UsageFile(home);changed=update;sample=testSource??current.Current;
        try{
            var data=storage.Read();
            // Only the user-facing toggle can start collection on an unconfigured profile.
            book=new UsageBook(data);day=DateTime.Today;dirty=book.Rollover(day);Publish();
            timer=new Timer(Tick,null,Timeout.Infinite,Timeout.Infinite);
            if(testSource==null)try{SystemEvents.SessionSwitch+=OnSession;subscribed=true;}catch{}
        }catch{
            view=new UsageView{Available=false,Enabled=false,Trouble="无法读取统计文件，统计已停止，原文件保留。"};
        }
    }
    void Publish(){
        view=book.Summary(day);
        if(dirty){
            try{storage.Write(book.Data);dirty=false;}
            catch{view.Trouble="统计暂时无法保存，正在重试。";}
        }
    }
    void OnSession(object sender,SessionSwitchEventArgs e){
        lock(gate){
            if(closed||book==null)return;
            if(e.Reason==SessionSwitchReason.SessionLock||e.Reason==SessionSwitchReason.RemoteDisconnect||e.Reason==SessionSwitchReason.ConsoleDisconnect)locked=true;
            if(e.Reason==SessionSwitchReason.SessionUnlock||e.Reason==SessionSwitchReason.RemoteConnect||e.Reason==SessionSwitchReason.ConsoleConnect)locked=false;
            book.PauseSession();revision++;
        }
    }
    public void Bind(Snapshot snapshot){
        lock(gate){
            if(closed||book==null||snapshot.Problem!="")return;
            bool first=index==null;
            index=new UsageIndex(snapshot.Items);
            day=DateTime.Today;
            dirty|=book.Reindex(index.Keys,day,index.ProductOnly);Publish();
            if(first&&book.Data.Enabled)timer.Change(0,1000);
        }
    }
    public void Switch(){
        lock(gate){
            if(closed||book==null)return;
            bool start=!book.Data.Enabled;
            book.Data.Enabled=start;book.PauseSession();revision++;
            day=DateTime.Today;book.Rollover(day);dirty=true;Publish();
            if(start&&index!=null)timer.Change(0,1000);else timer.Change(Timeout.Infinite,Timeout.Infinite);
        }
        changed();
    }
    public void Preferences(int days,FrequencySort sort){
        if(days!=7&&days!=30)return;
        lock(gate){
            if(closed||book==null)return;
            if(book.Data.Days==days&&book.Data.Sort==(int)sort)return;
            book.Data.Days=days;book.Data.Sort=(int)sort;dirty=true;Publish();
        }
        changed();
    }
    void Tick(object _){
        UsageIndex active;int number;
        lock(gate){
            if(closed||locked||reading||book==null||!book.Data.Enabled||index==null)return;
            reading=true;active=index;number=revision;
        }
        bool update=false;
        try{
            string key=null;
            try{if(active.Keys.Count+active.ProductOnly.Count!=0)key=sample(active,clock.ElapsedMilliseconds);}catch{}
            lock(gate){
                if(closed||number!=revision||locked||!book.Data.Enabled)return;
                DateTime now=DateTime.Today;
                if(now!=day){day=now;dirty|=book.Rollover(day);update=true;}
                if(book.Sample(key,clock.ElapsedMilliseconds,day)){dirty=true;update=true;}
                if(dirty||update){Publish();update=true;}
            }
        }finally{lock(gate){reading=false;}}
        if(update)changed();
    }
    public void Dispose(){
        if(subscribed)SystemEvents.SessionSwitch-=OnSession;
        lock(gate){closed=true;if(timer!=null)timer.Dispose();if(book!=null&&dirty)Publish();}
    }
}
}
