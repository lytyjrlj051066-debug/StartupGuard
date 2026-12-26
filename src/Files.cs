using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
namespace StartupGuard {
internal sealed class Catalog {
    sealed class Meta{public string Status="",Product="",Version="",Company="";public long Stamp;}
    Dictionary<string,Meta> cache=new Dictionary<string,Meta>(StringComparer.OrdinalIgnoreCase);
    Meta Read(string path){
        if(String.IsNullOrEmpty(path))return new Meta{Status="无独立文件"};
        if(!Util.Local(path))return new Meta{Status="未核实路径"};
        try{
            var info=new FileInfo(path);
            var attrs=File.GetAttributes(path);
            if((attrs&(FileAttributes.Offline|FileAttributes.ReparsePoint|FileAttributes.Directory))!=0)return new Meta{Status="未读取特殊文件"};
            long stamp=info.LastWriteTimeUtc.Ticks ^ info.Length;
            Meta m;
            if(cache.TryGetValue(path,out m) && m.Stamp==stamp)return m;
            m=new Meta{Stamp=stamp,Status="文件存在"};
            if(Regex.IsMatch(path,@"(?i)\.(exe|dll|sys|ocx|com|scr)$")){
                try{var v=FileVersionInfo.GetVersionInfo(path);m.Company=Util.Safe(v.CompanyName);m.Version=Util.Safe(v.FileVersion);m.Product=Util.Safe(v.ProductName);}catch{}
            }
            if(cache.Count>5000)cache.Clear();cache[path]=m;
            return m;
        }catch(FileNotFoundException){return new Meta{Status="目标未找到"};}
        catch(DirectoryNotFoundException){return new Meta{Status="目标未找到"};}
        catch{return new Meta{Status="无权或无法核实"};}
    }
    public void Enrich(Entry e){
        Meta m=Read(e.File);e.Status=m.Status;e.Company=m.Company;e.Version=m.Version;e.Product=m.Product;
        bool system=(m.Product.IndexOf("Windows",StringComparison.OrdinalIgnoreCase)>=0 && m.Company.IndexOf("Microsoft",StringComparison.OrdinalIgnoreCase)>=0);
        bool use=!Util.SharedHost(e.File) && !system && m.Product!="" && m.Product.Length<100 && !Regex.IsMatch(m.Product,@"(?i)^(setup|installer|updater|update|application|launcher|service)$");
        if(use){
            e.Group=m.Product;e.GroupKey=("product:"+m.Company+"|"+m.Product).ToUpperInvariant();
        }else if(e.File!="" && Util.Local(e.File)&&!Util.SharedHost(e.File) && !system){
            e.Group=Util.NameOnly(e.File);e.GroupKey="file:"+e.File.ToUpperInvariant();
        }else{e.Group=e.Name;e.GroupKey="single:"+e.Id;}
        if(e.Group=="")e.Group=e.Name;
    }
}
internal static class Trust {
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct FileData {public uint size;[MarshalAs(UnmanagedType.LPWStr)]public string path;public IntPtr handle,subject;}
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct Data {public uint size;public IntPtr policy,sip;public uint ui,revoke,choice;public IntPtr file;public uint action;public IntPtr state,url;public uint flags,context;public IntPtr settings;}
    [DllImport("wintrust.dll",ExactSpelling=true)]static extern int WinVerifyTrust(IntPtr hwnd,ref Guid action,ref Data data);
    public static string Verify(string path){
        if(!Util.Local(path)||!File.Exists(path))return "没有可核验的本地文件";
        try{var a=File.GetAttributes(path);if((a&(FileAttributes.Offline|FileAttributes.ReparsePoint|FileAttributes.Directory))!=0)return "跳过特殊文件";}catch{return "无法读取";}
        var file=new FileData{size=(uint)Marshal.SizeOf(typeof(FileData)),path=path};
        IntPtr p=Marshal.AllocHGlobal((int)file.size);Marshal.StructureToPtr(file,p,false);
        Guid id=new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
        var t=new Data{size=(uint)Marshal.SizeOf(typeof(Data)),ui=2,choice=1,file=p,action=1,flags=0x1010};
        try{
            int rc=WinVerifyTrust(new IntPtr(-1),ref id,ref t);
            if(rc==0){
                string name="";try{using(var cert=new X509Certificate2(X509Certificate.CreateFromSignedFile(path)))name=cert.GetNameInfo(X509NameType.SimpleName,false);}catch{}
                return Util.Join("嵌入签名通过离线核验",Util.Safe(name));
            }
            if(rc==unchecked((int)0x800B0100))return "未发现嵌入签名，未查系统编录";
            return "离线未能验证  0x"+rc.ToString("X8");
        }catch{return "签名核验不可用";}finally{
            if(t.state!=IntPtr.Zero){t.action=2;WinVerifyTrust(new IntPtr(-1),ref id,ref t);}
            Marshal.DestroyStructure(p,typeof(FileData));Marshal.FreeHGlobal(p);
        }
    }
}
}
