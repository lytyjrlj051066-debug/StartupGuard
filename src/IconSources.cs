using System;
using System.IO;
using System.Text.RegularExpressions;
using System.Linq;
using System.Collections.Generic;
using System.Windows.Media.Imaging;
using System.Xml.Linq;
using Microsoft.Win32;
namespace StartupGuard {
internal static partial class AppIcons{
    static BitmapSource Package(Entry e){
        if(e.Source!=Util.Sources[5]||String.IsNullOrWhiteSpace(e.Origin))return null;
        return CachedRead("app|"+e.Origin,()=>{
            int div=e.Origin.LastIndexOf(" / ",StringComparison.Ordinal);
            if(div<1)return null;
            string xml=e.Origin.Substring(0,div),task=e.Origin.Substring(div+3);
            if(!xml.EndsWith(@"\AppxManifest.xml",StringComparison.OrdinalIgnoreCase)||!Here(xml))return null;
            XElement doc;using(var f=new StreamReader(xml,true))doc=Util.Xml(f);
            var node=doc.Descendants().FirstOrDefault(n=>n.Name.LocalName=="StartupTask"&&Util.Attr(n,"TaskId")==task);
            if(node==null)return null;
            var app=node.Ancestors().FirstOrDefault(n=>n.Name.LocalName=="Application");
            var visual=app==null?null:app.Elements().FirstOrDefault(n=>n.Name.LocalName=="VisualElements");
            var props=doc.Elements().FirstOrDefault(n=>n.Name.LocalName=="Properties");
            var dir=Util.Dir(xml);
            var images=new[]{Util.Attr(visual,"Square44x44Logo"),Util.Attr(visual,"Square30x30Logo"),Util.Attr(visual,"SmallLogo"),Util.Node(props,"Logo"),Util.Attr(visual,"Square150x150Logo"),Util.Attr(visual,"Logo")};
            foreach(string rel in images.Where(s=>!String.IsNullOrWhiteSpace(s)).Distinct()){
                var img=Variant(dir,rel);if(img!=null)return img;
            }
            return null;
        });
    }
    static int Score(string file){
        var name=Path.GetFileNameWithoutExtension(file);
        var m=Regex.Match(name,@"(?i)(?:targetsize-|scale-)(\d{1,4})(?:\D|$)");
        int size=m.Success?Int32.Parse(m.Groups[1].Value):44;
        if(name.IndexOf("scale-",StringComparison.OrdinalIgnoreCase)>=0)size=44*size/100;
        int quality=Math.Abs(64-size)+(size<48?20:0);
        if(name.IndexOf("altform-lightunplated",StringComparison.OrdinalIgnoreCase)>=0)quality-=15;
        else if(name.IndexOf("altform-unplated",StringComparison.OrdinalIgnoreCase)>=0)quality-=8;
        if(name.IndexOf("contrast-",StringComparison.OrdinalIgnoreCase)>=0)quality+=500;
        return quality;
    }
    static BitmapSource Variant(string root,string rel){
        try{
            if(rel.IndexOfAny(new[]{'*','?',':','|','<' ,'>'})>=0||Path.IsPathRooted(rel)||!rel.EndsWith(".png",StringComparison.OrdinalIgnoreCase))return null;
            string path=Path.GetFullPath(Path.Combine(root,rel)),dir=Util.Dir(path),stem=Util.NameOnly(path);
            if(!path.StartsWith(root.TrimEnd('\\')+"\\",StringComparison.OrdinalIgnoreCase)||stem==""||!Here(dir,true))return null;
            var paths=Directory.EnumerateFiles(dir,stem+"*.png").Where(p=>p.Equals(path,StringComparison.OrdinalIgnoreCase)||Util.FileName(p).StartsWith(stem+".",StringComparison.OrdinalIgnoreCase)).Take(96).OrderBy(Score);
            foreach(var file in paths.Take(4)){
                if(!Here(file))continue;
                using(var input=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
                    if(input.Length>4194304||input.Length<24)continue;
                    byte[] h=new byte[24];if(input.Read(h,0,h.Length)!=h.Length||h[0]!=137||h[1]!=80||h[2]!=78||h[3]!=71)continue;
                    int w=(h[18]<<8)|h[19],height=(h[22]<<8)|h[23];
                    if(h[16]+h[17]+h[20]+h[21]!=0||w<1||height<1||w>2048||height>2048||w>height*2||height>w*2)continue;
                    input.Position=0;
                    var bmp=new BitmapImage();bmp.BeginInit();bmp.StreamSource=input;bmp.CacheOption=BitmapCacheOption.OnLoad;
                    bmp.CreateOptions=BitmapCreateOptions.IgnoreColorProfile;bmp.DecodePixelWidth=Math.Min(64,w);bmp.EndInit();bmp.Freeze();
                    var visible=VisibleImage(bmp);if(visible!=null)return visible;
                }
            }
        }catch{}
        return null;
    }
    sealed class Registration{public string Name,Folder,File;public int Index;}
    static List<Registration> registered;
    static DateTime lastRegistry;
    static string Norm(string name){return Regex.Replace(name??"", @"[®™©]|\(R\)|\s+", "",RegexOptions.IgnoreCase).ToUpperInvariant();}
    static List<Registration> ReadPrograms(){
        var result=new List<Registration>();
        foreach(var hive in new[]{Registry.CurrentUser,Registry.LocalMachine})
        foreach(string key in new[]{Sources.Cv+"Uninstall",@"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"}){
            try{using(var root=hive.OpenSubKey(key,false)){
                if(root==null)continue;
                foreach(string sub in root.GetSubKeyNames())try{
                    using(var k=root.OpenSubKey(sub,false)){
                        if(k==null)continue;
                        string raw=Convert.ToString(k.GetValue("DisplayIcon","")).Trim();
                        string name=Norm(Convert.ToString(k.GetValue("DisplayName","")));
                        if(raw==""||name.Length<3||raw.StartsWith("@"))continue;
                        int index=0,comma=raw.LastIndexOf(',');
                        if(comma>0&&Int32.TryParse(raw.Substring(comma+1),out index))raw=raw.Substring(0,comma);
                        string icon=Util.CleanPath(raw);
                        if(!Util.Local(icon)||Regex.IsMatch(Util.NameOnly(icon),@"(?i)^unins|^uninst|^msiexec$|^setup$"))continue;
                        string folder=Util.CleanPath(Convert.ToString(k.GetValue("InstallLocation","")));
                        if(!Util.Local(folder)||folder.Length<=6)folder=Util.Dir(icon);
                        result.Add(new Registration{Name=name,Folder=folder.TrimEnd('\\')+"\\",File=icon,Index=index});
                    }
                }catch{}
            }}catch{}
        }
        return result;
    }
    static BitmapSource Registered(Entry e){
        if(e==null||String.IsNullOrEmpty(e.File)||!Util.Local(e.File))return null;
        if(registered==null||DateTime.UtcNow>lastRegistry.AddMinutes(8)){registered=ReadPrograms();lastRegistry=DateTime.UtcNow;}
        string product=Norm(e.Product),title=Norm(e.Group);
        bool system=e.File.StartsWith(Util.Win+"\\",StringComparison.OrdinalIgnoreCase);
        var matches=registered.Where(r=>r.Name==product||r.Name==title||r.File.Equals(e.File,StringComparison.OrdinalIgnoreCase)).ToList();
        foreach(var entry in matches.OrderByDescending(r=>e.File.StartsWith(r.Folder,StringComparison.OrdinalIgnoreCase))){
            if(!e.File.StartsWith(entry.Folder,StringComparison.OrdinalIgnoreCase)&&matches.Count>1)continue;
            var image=Resource(entry.File,entry.Index);if(image!=null)return image;
        }
        if(!system&&product.Length>=4&&e.Company!=""){
            var candidates=registered.Where(r=>r.Folder.Length>7&&e.File.StartsWith(r.Folder,StringComparison.OrdinalIgnoreCase)&&(r.Name.StartsWith(product,StringComparison.OrdinalIgnoreCase)||product.StartsWith(r.Name,StringComparison.OrdinalIgnoreCase))).ToList();
            if(candidates.Count==1)return Resource(candidates[0].File,candidates[0].Index);
        }
        return null;
    }
}
}
