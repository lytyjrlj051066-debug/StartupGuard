using System;
using System.IO;
using System.Text.RegularExpressions;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
namespace StartupGuard{
internal static partial class AppIcons{
    sealed class MenuLink{public string Name,Path,Target,Folder; public bool Read;}
    static List<MenuLink> shortcuts;
    static DateTime menuTime;
    static List<MenuLink> Menu(){
        if(shortcuts!=null&&DateTime.UtcNow<menuTime.AddMinutes(10))return shortcuts;
        var result=new List<MenuLink>();
        foreach(var area in new[]{Environment.SpecialFolder.Programs,Environment.SpecialFolder.CommonPrograms}){
            string baseDir=Environment.GetFolderPath(area,Environment.SpecialFolderOption.DoNotVerify);
            if(!Here(baseDir,true))continue;
            var pending=new Queue<string>();pending.Enqueue(baseDir);
            int folders=0;
            while(pending.Count>0&&result.Count<1800&&folders++<384){
                string dir=pending.Dequeue();
                try{
                    foreach(string sub in Directory.GetDirectories(dir)){
                        if(Here(sub,true)&&sub.Length-baseDir.Length<260)pending.Enqueue(sub);
                    }
                    foreach(string link in Directory.GetFiles(dir,"*.lnk")){
                        string name=Util.NameOnly(link);
                        if(Regex.IsMatch(name,@"(?i)uninstall|remove|readme|help|卸载|帮助|自述|说明|移除|设置|文档|网站|主页"))continue;
                        result.Add(new MenuLink{Name=Norm(name),Path=link});
                    }
                }catch{}
            }
        }
        shortcuts=result;menuTime=DateTime.UtcNow;return shortcuts;
    }
    static void Inspect(MenuLink l){
        if(l.Read)return;l.Read=true;
        try{
            if(!Here(l.Path))return;
            string path,args;Sources.ReadLink(l.Path,out path,out args);path=Util.CleanPath(path);
            if(!path.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)||!Util.Local(path)||Shared(path))return;
            if(Regex.IsMatch(Util.NameOnly(path),@"(?i)^unins|^msiexec$|^setup$"))return;
            l.Target=path;l.Folder=Util.Dir(path);
        }catch{}
    }
    static bool Same(string a,string b){return !String.IsNullOrWhiteSpace(a)&&String.Equals(a,b,StringComparison.OrdinalIgnoreCase);}
    static Dictionary<string,string> knownProducts;
    static DateTime productsTime;
    static BitmapSource MainProduct(Entry e){
        if(string.IsNullOrWhiteSpace(e.Product)||string.IsNullOrWhiteSpace(e.Company))return null;
        string product=Norm(e.Product),company=Norm(e.Company);
        if(product.Length<4||product.Contains("WINDOWS")||company.Length<3)return null;
        if(knownProducts==null||DateTime.UtcNow>productsTime.AddMinutes(10)){
            knownProducts=new Dictionary<string,string>();
            var confidence=new Dictionary<string,int>();
            foreach(var hive in new[]{Registry.CurrentUser,Registry.LocalMachine}){
                try{using(var paths=hive.OpenSubKey(Sources.Cv+"App Paths",false)){
                    if(paths==null)continue;
                    foreach(var sub in paths.GetSubKeyNames().Take(350)){
                        try{using(var k=paths.OpenSubKey(sub,false)){
                            if(k==null)continue;
                            var path=Util.CleanPath(Convert.ToString(k.GetValue("","")));
                            if(!path.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)||!Here(path)||Shared(path))continue;
                            var info=FileVersionInfo.GetVersionInfo(path);
                            var key=Norm(info.ProductName)+"|"+Norm(info.CompanyName);
                            var description=Norm(info.FileDescription);
                            var score=description==Norm(info.ProductName)?3:Norm(Util.NameOnly(path))==Norm(info.ProductName)?2:1;
                            if(score==1&&Regex.IsMatch(description,@"(?i)diagnostic|updater|uninstall|installer|helper|diagnose|诊断|卸载|安装程序"))continue;
                            int previous;
                            if(!confidence.TryGetValue(key,out previous)||score>previous){knownProducts[key]=path;confidence[key]=score;}
                            else if(score==previous&&!Same(knownProducts[key],path))knownProducts[key]="";
                        }}catch{}
                    }
                }}catch{}
            }
            productsTime=DateTime.UtcNow;
        }
        string target;return knownProducts.TryGetValue(product+"|"+company,out target)?Resource(target):null;
    }
    static BitmapSource FromShortcut(MenuLink link){
        return CachedRead("menu|"+link.Path,()=>{
            try{int n;string file=Sources.LinkIcon(link.Path,out n);var image=Resource(file,n);if(image!=null)return image;}catch{}
            return Resource(link.Target);
        });
    }
    static BitmapSource ApplicationLink(Entry e){
        if(String.IsNullOrWhiteSpace(e.File)||!Util.Local(e.File)||Shared(e.File))return null;
        string folder=Util.Dir(e.File);
        string product=Norm(e.Product),title=Norm(e.Group),exe=Norm(Util.NameOnly(e.File)),leaf=Norm(Util.FileName(folder));
        bool system=e.File.StartsWith(Util.Win+"\\",StringComparison.OrdinalIgnoreCase);
        bool fromApp=e.Source==Util.Sources[0]||e.Source==Util.Sources[1]||e.Source==Util.Sources[5];
        if(system&&e.Source!=Util.Sources[8]&&!fromApp)return null;
        if(system&&e.Company!=null&&e.Company.StartsWith("Microsoft",StringComparison.OrdinalIgnoreCase)&&product.Contains("WINDOWS"))return null;
        return CachedRead("related|"+product+"|"+e.File,()=>{
            // Match the actual executable or a product identity, not a bare publisher.
            var candidates=Menu().Where(x=>x.Name.Length>=3&&(x.Name==product||x.Name==title||x.Name==exe||
                (!system&&x.Name==leaf)||(product.Length>=5&&Regex.IsMatch(x.Name,"^"+Regex.Escape(product)+@"20\d\d$")))).ToList();
            foreach(var l in candidates)Inspect(l);
            foreach(var l in candidates.Where(x=>x.Target!=null).OrderByDescending(x=>Same(x.Target,e.File))){
                bool identical=Same(l.Target,e.File);
                bool main=!system&&Same(l.Folder,folder)&&(l.Name==product||l.Name==title||l.Name==leaf||Norm(Util.NameOnly(l.Target))==leaf);
                bool exactName=product.Length>=6&&l.Name==product&&candidates.Count(x=>x.Name==product)==1;
                if(!identical&&!main&&!exactName)continue;
                var im=FromShortcut(l);if(im!=null)return im;
            }
            if(!system&&fromApp&&folder.Length>8&&!Regex.IsMatch(leaf,@"^(BIN|PROGRAMFILES|PROGRAMFILES\(X86\)|APPLICATION|DESKTOP|DOWNLOADS|TOOLS|APPDATA|PROGRAMDATA)$")){
                string conventional=Path.Combine(folder,Util.FileName(folder)+".exe");
                if(!Same(conventional,e.File)&&Here(conventional)){
                    var meta=FileVersionInfo.GetVersionInfo(conventional);
                    if(Norm(e.Company).Length>3&&Norm(meta.CompanyName)==Norm(e.Company))return Resource(conventional);
                }
            }
            return null;
        });
    }
}
}
