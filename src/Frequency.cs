using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Web.Script.Serialization;
namespace StartupGuard {
internal enum FrequencySort { High, Low, Original }
internal sealed class UsageData {
    public bool Enabled {get;set;}
    public int Days {get;set;}
    public int Sort {get;set;}
    public Dictionary<string,Dictionary<string,int>> Daily {get;set;}
    public UsageData(){Days=7;Daily=new Dictionary<string,Dictionary<string,int>>();}
}
internal sealed class UsageFile {
    static readonly byte[] salt=Encoding.UTF8.GetBytes("StartupGuard/usage/daily/1");
    readonly JavaScriptSerializer serializer=new JavaScriptSerializer{MaxJsonLength=5000000};
    public readonly string PathName;
    public UsageFile(string home) {
        string profile=Path.GetFileNameWithoutExtension(Archive.FileFor(home)).Substring("history-".Length);
        PathName=Path.Combine(home,"usage-"+profile+".bin");
    }
    public UsageData Read(){
        if(!File.Exists(PathName))return new UsageData();
        if(new FileInfo(PathName).Length>6000000)throw new InvalidDataException();
        byte[] plain=ProtectedData.Unprotect(File.ReadAllBytes(PathName),salt,DataProtectionScope.CurrentUser);
        var data=serializer.Deserialize<UsageData>(Encoding.UTF8.GetString(plain));
        if(data==null||data.Daily==null||data.Daily.Values.Any(b=>b==null))throw new InvalidDataException();
        if(data.Days!=7&&data.Days!=30)data.Days=7;
        if(data.Sort<0||data.Sort>2)data.Sort=0;
        return data;
    }
    public void Write(UsageData data){
        string scratch=PathName+".tmp";
        var secret=ProtectedData.Protect(Encoding.UTF8.GetBytes(serializer.Serialize(data)),salt,DataProtectionScope.CurrentUser);
        string home=Path.GetDirectoryName(PathName);Directory.CreateDirectory(home);
        if(File.Exists(scratch)&&(File.GetAttributes(scratch)&FileAttributes.ReparsePoint)!=0)throw new IOException();
        using(var file=new FileStream(scratch,FileMode.Create,FileAccess.Write,FileShare.None)){
            file.Write(secret,0,secret.Length);file.Flush(true);
        }
        if(File.Exists(PathName))File.Replace(scratch,PathName,null);else File.Move(scratch,PathName);
    }
}
internal sealed class UsageView {
    public readonly Dictionary<string,int> Week=new Dictionary<string,int>(),Month=new Dictionary<string,int>();
    public bool Enabled,Available=true;public int Days=7,Observed7,Observed30;
    public FrequencySort Sort;public string FirstDate="";public string Trouble="";
    public int? Count(string key,int days){
        int n;return key!=null&&(days==30?Month:Week).TryGetValue(key,out n)?(int?)n:null;
    }
    public string Label(string key,int days){
        int? n=Count(key,days);return n.HasValue?n.Value.ToString("N0")+" 次":"无数据";
    }
    public int Observed(int days){return days==30?Observed30:Observed7;}
}
internal sealed class UsageClock {
    public const long MinMs=10000,ReturnMs=300000;
    string focus;
    long begin,last=-1;
    bool handled;
    readonly Dictionary<string,long> recent=new Dictionary<string,long>();
    public void Interrupt(){focus=null;last=-1;handled=false;}
    public string Step(string key,long now){
        if(last>now){recent.Clear();Interrupt();}
        if(last>=0&&now-last>3200)Interrupt();
        last=now;
        if(key!=focus){
            focus=key;begin=now;handled=false;
            long seen;
            if(key!=null&&recent.TryGetValue(key,out seen)&&now-seen<ReturnMs)handled=true;
        }
        if(key==null)return null;
        if(handled){recent[key]=now;return null;}
        if(now-begin<MinMs)return null;
        handled=true;recent[key]=now;
        if(recent.Count>128)foreach(var old in recent.Keys.Where(k=>now-recent[k]>ReturnMs).ToArray())recent.Remove(old);
        return key;
    }
}
internal sealed class UsageBook {
    public readonly UsageData Data;
    readonly UsageClock clock=new UsageClock();
    readonly Dictionary<string,string> groups=new Dictionary<string,string>();
    readonly Dictionary<string,string> potential=new Dictionary<string,string>();
    static string Day(DateTime d){return d.ToString("yyyyMMdd",CultureInfo.InvariantCulture);}
    public UsageBook(UsageData data){Data=data;}
    public bool Reindex(IEnumerable<string> keys,DateTime today,IEnumerable<string> productOnly=null){
        groups.Clear();potential.Clear();
        foreach(string key in keys.Distinct())if(!String.IsNullOrEmpty(key))groups[key]=Util.Hash("group:"+key);
        if(productOnly!=null)foreach(string key in productOnly){
            string code=Util.Hash("group:"+key);
            if(Data.Daily.Values.Any(bucket=>bucket.ContainsKey(code)))groups[key]=code;
            else potential[key]=code;
        }
        return Rollover(today);
    }
    public bool Rollover(DateTime day){
        bool changed=false;
        foreach(string key in Data.Daily.Keys.ToArray()){
            DateTime d;
            if(!DateTime.TryParseExact(key,"yyyyMMdd",CultureInfo.InvariantCulture,DateTimeStyles.None,out d)||d<day.Date.AddDays(-29)){
                Data.Daily.Remove(key);changed=true;
            }
        }
        if(!Data.Enabled||groups.Count==0)return changed;
        string date=Day(day);Dictionary<string,int> bucket;
        if(!Data.Daily.TryGetValue(date,out bucket)){Data.Daily[date]=bucket=new Dictionary<string,int>();changed=true;}
        foreach(var code in groups.Values)if(!bucket.ContainsKey(code)){bucket[code]=0;changed=true;}
        return changed;
    }
    public void PauseSession(){clock.Interrupt();}
    public bool Sample(string groupKey,long ticks,DateTime day){
        if(!Data.Enabled){clock.Interrupt();return false;}
        string code;
        if(groupKey==null||(!groups.TryGetValue(groupKey,out code)&&!potential.TryGetValue(groupKey,out code)))code=null;
        string add=clock.Step(code,ticks);
        if(add==null)return false;
        if(!groups.ContainsKey(groupKey)){groups[groupKey]=add;potential.Remove(groupKey);}
        Rollover(day);
        var bucket=Data.Daily[Day(day)];bucket[add]++;return true;
    }
    public UsageView Summary(DateTime day){
        var view=new UsageView{Enabled=Data.Enabled,Days=Data.Days,Sort=(FrequencySort)Data.Sort};
        for(int n=0;n<30;n++){
            var d=day.Date.AddDays(-n);Dictionary<string,int> values;
            if(!Data.Daily.TryGetValue(Day(d),out values))continue;
            view.FirstDate=d.ToString("yyyy-MM-dd");
            if(n<7)view.Observed7++;view.Observed30++;
            foreach(var pair in groups){
                int value;if(!values.TryGetValue(pair.Value,out value))continue;
                Accumulate(view.Month,pair.Key,value);if(n<7)Accumulate(view.Week,pair.Key,value);
            }
        }
        return view;
    }
    static void Accumulate(Dictionary<string,int> totals,string key,int value){int count;totals.TryGetValue(key,out count);totals[key]=count+value;}
}
}
