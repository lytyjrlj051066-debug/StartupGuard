using System;
using System.IO;
using System.Text.RegularExpressions;
using System.Linq;
using System.Collections.Generic;
using System.ComponentModel;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using System.Threading;
using System.Runtime.InteropServices;
using System.Xml.Linq;
using Microsoft.Win32;
namespace StartupGuard {
internal sealed partial class Line {
    public event PropertyChangedEventHandler PropertyChanged;
    ImageSource picture; bool requested;
    public ImageSource AppIcon {
        get{
            if(!requested&&Report==null){
                requested=true;
                AppIcons.Enqueue(this,Dispatcher.CurrentDispatcher);
            }
            return picture;
        }
    }
    internal void Complete(BitmapSource image){
        if(image==null||picture!=null)return;
        picture=image;var handler=PropertyChanged;
        if(handler!=null)handler(this,new PropertyChangedEventArgs("AppIcon"));
    }
    internal IEnumerable<Entry> IconCandidates(){
        if(Group!=null)return Group;
        if(Change!=null)return new[]{Change.After,Change.Before}.Where(x=>x!=null);
        return Item==null?Enumerable.Empty<Entry>():new[]{Item};
    }
}
internal static partial class AppIcons {
    // Only generated list containers request images. A single worker owns all extraction caches.
    sealed class Job {public WeakReference Row; public Dispatcher UI;}
    static readonly object gate=new object();
    static readonly Stack<Job> jobs=new Stack<Job>();
    static bool active;
    internal static void Enqueue(Line row,Dispatcher ui){
        lock(gate){
            jobs.Push(new Job{Row=new WeakReference(row),UI=ui});
            if(active)return;
            active=true;
            var worker=new Thread(Run){IsBackground=true,Name="StartupGuard.Icons",Priority=ThreadPriority.BelowNormal};
            worker.SetApartmentState(ApartmentState.STA);worker.Start();
        }
    }
    static void Run(){
        while(true){
            Job job;
            lock(gate){if(jobs.Count==0){active=false;return;}job=jobs.Pop();}
            try{
                if(job.UI.HasShutdownStarted)continue;
                var row=job.Row.Target as Line;if(row==null)continue;
                var image=Find(row.IconCandidates(),row.Group!=null);
                if(image!=null&&!job.UI.HasShutdownStarted){
                    var owner=row;
                    job.UI.BeginInvoke(DispatcherPriority.Background,new Action(()=>owner.Complete(image)));
                }
            }catch{ /* Unknown, missing and unsupported icons leave the category symbol in place. */ }
        }
    }
    internal static bool Idle{get{lock(gate)return !active&&jobs.Count==0;}}
    sealed class Cached { public DateTime Until;public BitmapSource Image; }
    static readonly Dictionary<string,Cached> cache=new Dictionary<string,Cached>(StringComparer.OrdinalIgnoreCase);
    static readonly Queue<string> order=new Queue<string>();
    static int generation,seen;
    public static void Reset(){Interlocked.Increment(ref generation);}
    static BitmapSource CachedRead(string key,Func<BitmapSource> read){
        Cached m;DateTime now=DateTime.UtcNow;
        if(!cache.TryGetValue(key,out m)){
            if(order.Count>=384)cache.Remove(order.Dequeue());
            order.Enqueue(key);cache[key]=m=new Cached();
        }else if(m.Until>now)return m.Image;
        try{m.Image=read();}catch{m.Image=null;}
        m.Until=now.AddSeconds(m.Image==null?90:450);
        return m.Image;
    }
    // No registered shell extension or file association is invoked to open the target.
    [DllImport("shell32.dll",ExactSpelling=true,CharSet=CharSet.Unicode)]
    static extern int SHDefExtractIconW(string file,int index,uint flags,out IntPtr large,IntPtr small,uint size);
    [DllImport("user32.dll")]static extern bool DestroyIcon(IntPtr icon);
    static readonly FileAttributes avoid=FileAttributes.ReparsePoint|FileAttributes.Offline|(FileAttributes)0x440000;
    static bool Here(string file,bool directory=false){
        try{
            if(!Util.Local(file)||file.Length>32700)return false;
            string path=Path.GetFullPath(file);
            for(string dir=Path.GetDirectoryName(path);dir!=null&&dir.Length>3;dir=Path.GetDirectoryName(dir))
                if((File.GetAttributes(dir)&avoid)!=0)return false;
            var a=File.GetAttributes(path);
            return (a&avoid)==0&&((a&FileAttributes.Directory)!=0)==directory;
        }catch{return false;}
    }
    static BitmapSource Resource(string path,int index=0){
        if(String.IsNullOrEmpty(path)||!Regex.IsMatch(path,@"(?i)\.(exe|dll|ico|ocx|cpl|icl|scr|sys|mun)$"))return null;
        return CachedRead("res|"+index+"|"+path,()=>{
            if(!Here(path))return null;
            IntPtr handle=IntPtr.Zero;
            try{
                int hr=SHDefExtractIconW(path,index,0,out handle,IntPtr.Zero,64);
                if(hr!=0||handle==IntPtr.Zero)return null;
                var image=Imaging.CreateBitmapSourceFromHIcon(handle,Int32Rect.Empty,BitmapSizeOptions.FromEmptyOptions());
                image.Freeze();return VisibleImage(image);
            }finally{if(handle!=IntPtr.Zero)DestroyIcon(handle);}
        });
    }
    static BitmapSource VisibleImage(BitmapSource bitmap){
        if(bitmap==null||bitmap.PixelWidth<1||bitmap.PixelHeight<1||bitmap.PixelWidth>256||bitmap.PixelHeight>256)return null;
        var src=new FormatConvertedBitmap(bitmap,PixelFormats.Bgra32,null,0);
        int w=src.PixelWidth,h=src.PixelHeight;
        byte[] px=new byte[w*h*4];src.CopyPixels(px,w*4,0);
        int visible=0,white=0;
        for(int i=0;i<px.Length;i+=4)if(px[i+3]>30){
            visible++;if(px[i]>235&&px[i+1]>235&&px[i+2]>235)white++;
        }
        if(visible<4)return null;
        if(white>visible*.94){
            // White transparent monochrome logos need a neutral background on the white list.
            var view=new DrawingVisual();
            using(var dc=view.RenderOpen()){
                dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(59,89,130)),null,new Rect(0,0,64,64),12,12);
                dc.DrawImage(bitmap,new Rect(6,6,52,52));
            }
            var image=new RenderTargetBitmap(64,64,96,96,PixelFormats.Pbgra32);image.Render(view);image.Freeze();return image;
        }
        var copy=BitmapSource.Create(w,h,96,96,PixelFormats.Bgra32,null,px,w*4);copy.Freeze();return copy;
    }
    static BitmapSource Link(Entry e){
        string shortcut=e.Origin;
        if(e.Source!=Util.Sources[1]||String.IsNullOrEmpty(shortcut)||!shortcut.EndsWith(".lnk",StringComparison.OrdinalIgnoreCase))return null;
        return CachedRead("lnk|"+shortcut,()=>{
            if(!Here(shortcut))return null;
            int n;var file=Sources.LinkIcon(shortcut,out n);
            return Resource(file,n);
        });
    }
    static int Priority(Entry e){
        string path=e.File??"";
        if(e.Source==Util.Sources[1]||e.Source==Util.Sources[5]||e.Source==Util.Sources[0])return 0;
        if(!path.EndsWith(".exe",StringComparison.OrdinalIgnoreCase))return 5;
        if(Util.SharedHost(path))return 6;
        if(Regex.IsMatch(Util.FileName(path),@"(?i)update|install|setup|unins|helper|service|crash|report|worker|taskhost"))return 3;
        return 1;
    }
    static bool Shared(string path){
        var n=Util.NameOnly(path);
        return Util.SharedHost(path)&&!new[]{"explorer","update","updater","setup"}.Contains(n,StringComparer.OrdinalIgnoreCase);
    }
    internal static BitmapSource Find(IEnumerable<Entry> choices,bool grouped){
        int current=Volatile.Read(ref generation);
        if(current!=seen){cache.Clear();order.Clear();registered=null;shortcuts=null;knownProducts=null;seen=current;}
        var entries=(grouped?choices.OrderBy(Priority):choices).ToList();
        foreach(var e in entries){
            var image=Link(e)??Package(e);if(image!=null)return image;
            image=ApplicationLink(e);
            if(image!=null)return image;
            if(Priority(e)<=1&&!Shared(e.File)&&!String.IsNullOrEmpty(e.File)&&e.File.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)){
                image=Resource(e.File);if(image!=null)return image;
            }
        }
        foreach(var e in entries){var image=MainProduct(e)??Registered(e);if(image!=null)return image;}
        foreach(var e in entries.Where(e=>!Shared(e.File))){
            var image=Resource(e.File);if(image!=null)return image;
        }
        return null;
    }
}
}
