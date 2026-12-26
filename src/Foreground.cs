using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using System.Runtime.InteropServices;
using System.Diagnostics;
using System.Threading;
using Microsoft.Win32;
namespace StartupGuard {
internal sealed class UsageIndex {
    readonly Dictionary<string,string> routes=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string,string> families=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string,string> products=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
    public readonly HashSet<string> Keys=new HashSet<string>();
    public readonly HashSet<string> ProductOnly=new HashSet<string>();
    static void Add(Dictionary<string,string> index,string match,string key){
        if(String.IsNullOrWhiteSpace(match))return;
        string existing;
        if(index.TryGetValue(match,out existing)&&existing!=key)index[match]=null;else index[match]=key;
    }
    static string Direct(string value){
        if(String.IsNullOrWhiteSpace(value)||!Regex.IsMatch(value,@"(?i)^[a-z]:\\[^*?<>""|\r\n:]+\.exe$"))return "";
        return value;
    }
    static bool SystemFolder(string p){return p.StartsWith(Util.Win+"\\",StringComparison.OrdinalIgnoreCase);}
    static string ProductId(string product,string company){
        if(String.IsNullOrWhiteSpace(product)||String.IsNullOrWhiteSpace(company)||product.Length<3||
          Regex.IsMatch(product,@"^(application|setup|installer|update|updater|launcher|service)$",RegexOptions.IgnoreCase)||
          (company.IndexOf("Microsoft",StringComparison.OrdinalIgnoreCase)>=0&&product.IndexOf("Windows",StringComparison.OrdinalIgnoreCase)>=0))return "";
        return product.Trim()+"|"+company.Trim();
    }
    public UsageIndex(IEnumerable<Entry> inventory){
        foreach(var e in inventory){
            if(e.Stale||e.Dormant||String.IsNullOrEmpty(e.GroupKey)||e.Status!="文件存在")continue;
            if(e.Source==Util.Sources[8]&&e.GroupKey.StartsWith("product:",StringComparison.OrdinalIgnoreCase)){
                string id=ProductId(e.Product,e.Company);
                if(id!="")Add(products,id,e.GroupKey);
                continue;
            }
            bool packaged=e.Source==Util.Sources[5],task=e.Source==Util.Sources[2];
            if(!packaged&&!task&&e.Source!=Util.Sources[0]&&e.Source!=Util.Sources[1])continue;
            string path=Direct(e.File);
            if(path==""||Util.SharedHost(path)||(!packaged&&SystemFolder(path)))continue;
            string baseName=Util.NameOnly(path);
            if(Regex.IsMatch(baseName,@"(?i)(?:^unins|^setup|^install(?:er)?$|^bootstrapper|update(?:r)?(?:service|task)?$|crash(?:handler|reporter))"))continue;
            if(task&&(Regex.IsMatch(baseName,@"(?i)(?:helper|daemon|worker|service|launcher|telemetry|report|server|perfmon|background|check|diagnostic)")||
                Regex.IsMatch(e.When??"","事件触发|会话变化")&&!Regex.IsMatch(e.When??"","开机时|登录时")))continue;
            var group=e.GroupKey;Add(routes,path,group);
            string product=ProductId(e.Product,e.Company);
            if(product!="")Add(products,product,group);
            if(packaged&&!String.IsNullOrWhiteSpace(e.Detail)){
                var family=e.Detail.Split(new[]{" · "},StringSplitOptions.None)[0];
                if(Regex.IsMatch(family,@"^[a-zA-Z0-9.-]+_[a-zA-Z0-9]{13}$"))Add(families,family,group);
            }
        }
        foreach(var key in routes.Values.Concat(families.Values))if(key!=null)Keys.Add(key);
        foreach(var key in products.Values)if(key!=null&&!Keys.Contains(key))ProductOnly.Add(key);
    }
    public string Locate(string path,string family,Func<string,string> productAtPath){
        string key;
        if(!String.IsNullOrEmpty(family)&&families.TryGetValue(family,out key)&&key!=null)return key;
        if(String.IsNullOrEmpty(path))return null;
        if(routes.TryGetValue(path,out key))return key;
        if(products.Count==0||productAtPath==null||!Util.Local(path)||SystemFolder(path)||Util.SharedHost(path))return null;
        string match=productAtPath(path);
        return !String.IsNullOrEmpty(match)&&products.TryGetValue(match,out key)&&key!=null?key:null;
    }
    public static string ReadProduct(string file){
        try{
            var attrs=File.GetAttributes(file);
            if((attrs&(FileAttributes.Offline|FileAttributes.ReparsePoint|FileAttributes.Directory|(FileAttributes)0x440000))!=0)return null;
            var v=FileVersionInfo.GetVersionInfo(file);return ProductId(v.ProductName,v.CompanyName);
        }catch{return null;}
    }
}
internal sealed class ActiveApp {
    internal bool QuerySucceeded{get;private set;}
    [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr window,out uint pid);
    [DllImport("kernel32.dll")]static extern IntPtr OpenProcess(uint access,bool inheritHandle,uint pid);
    [DllImport("kernel32.dll")]static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]static extern bool QueryFullProcessImageNameW(IntPtr process,uint flags,StringBuilder file,ref int chars);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]static extern int GetPackageFamilyName(IntPtr process,ref int chars,StringBuilder family);
    readonly uint mine=(uint)Process.GetCurrentProcess().Id;
    uint lastPid;string lastMatch;long validUntil;
    public void Clear(){lastPid=0;lastMatch=null;validUntil=0;QuerySucceeded=false;}
    public string Current(UsageIndex index,long now){
        var window=GetForegroundWindow();uint pid;
        if(window==IntPtr.Zero||GetWindowThreadProcessId(window,out pid)==0||pid==0||pid==mine){Clear();return null;}
        if(lastPid==pid&&now<validUntil)return lastMatch;
        Clear();
        IntPtr process=OpenProcess(0x1000,false,pid);
        if(process==IntPtr.Zero)return null;
        try{
            int len=32768;var path=new StringBuilder(len);
            if(!QueryFullProcessImageNameW(process,0,path,ref len))return null;
            int n=256;var fam=new StringBuilder(n);
            string family=GetPackageFamilyName(process,ref n,fam)==0?fam.ToString():null;
            string key=index.Locate(path.ToString(),family,UsageIndex.ReadProduct);
            if(GetForegroundWindow()!=window)return null;
            lastPid=pid;validUntil=now+12000;lastMatch=key;QuerySucceeded=true;return key;
        }finally{CloseHandle(process);}
    }
}
}
