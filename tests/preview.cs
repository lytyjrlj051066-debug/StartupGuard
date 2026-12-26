using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Collections.Generic;
using System.Globalization;

namespace StartupGuard {
    // Compiled by the test runner only. Fixture pictures never come from an installed application.
    internal sealed partial class Line {
        internal void FixtureIcon(BitmapSource image) {
            requested = true;
            picture = null;
            Complete(image);
        }
    }
    internal sealed partial class Dashboard {
        internal ListBox Rows {get{return list;}}
        internal Button ToggleUsage {get{return pauseTracking;}}
        internal Button Mode {get{return sortPicker;}}
        internal string UsageMessage {get{return footer.Text;}}
        internal void SetPeriod(int days,FrequencySort sort){Choose(days,sort);}
        internal void RenderFixtureIcons(Func<Entry,BitmapSource> image){
            foreach (Line row in list.Items) {
                var first = row.IconCandidates().FirstOrDefault();
                if (first!=null) row.FixtureIcon(image(first));
            }
        }
    }
    internal static class Tester {
        static int passed;
        static string folder;
        static readonly string[] Names = {"云桥同步","清页笔记","光帧相册","声屿音乐","松塔日历","画布工具箱","远帆会议","星图助手","映山输入法","岸线备份","纸间阅读","飞梭快传"};
        static readonly string[] Files = {"CloudBridge","LeafNote","Lumina","AudioBay","PineCalendar","Palette","SailMeet","Atlas","MapleKeys","Shore","Page","Swift"};
        static readonly int[] Weeks = {27,38,19,23,11,15,9,6,5,2,0,0};
        static readonly int[] Months = {84,96,63,78,41,33,28,24,12,10,5,0};
        static readonly string[] Colors = {"#2771EE","#12A57D","#F98148","#8B57D6","#267CD0","#F05578","#209EAB","#444AAD","#EBAD27","#1B8174","#CE674B","#2876DF"};
        static readonly string[] Shapes = {
            "M17 45 C4 43 7 24 19 25 C23 6 48 13 47 28 C60 28 58 45 46 45 Z",
            "M16 17 Q16 12 21 12 H49 V43 Q49 52 41 52 H16 Z M23 22 V26 H42 V22 Z M23 31 V35 H38 V31 Z",
            "M9 46 L25 24 L36 39 L44 29 L57 46 Z M39 19 A6 6 0 1 1 51 19 A6 6 0 1 1 39 19",
            "M25 21 L48 14 V41 C48 50 32 51 32 44 C32 38 38 36 43 37 V24 L29 28 V46 C29 55 13 56 13 49 C13 43 19 41 25 42 Z",
            "M12 18 H52 V51 H12 Z M18 28 V45 H46 V28 Z M22 12 H26 V18 H22 Z M38 12 H42 V18 H38 Z M22 32 H28 V39 H22 Z",
            "M10 45 C22 43 13 37 25 34 L31 40 Q30 55 10 45 M26 30 L46 11 Q55 8 52 17 L34 37 Z",
            "M12 18 H40 V46 H12 Z M43 26 L54 19 V45 L43 38 Z",
            "M33 8 L38 25 L56 31 L38 37 L33 55 L27 37 L9 31 L27 25 Z",
            "M12 15 H52 V49 H12 Z M18 21 V43 H46 V21 Z M22 26 H42 V30 H22 Z M24 35 H40 V39 H24 Z",
            "M10 19 H24 L29 24 H54 V48 H10 Z M18 31 V36 H46 V31 Z",
            "M10 16 Q19 13 30 20 V50 Q21 44 10 46 Z M34 20 Q45 13 54 16 V46 Q43 44 34 50 Z",
            "M9 29 L55 11 L39 54 L29 36 L46 20 L25 33 Z"
        };
        static BitmapSource DrawIcon(int i){
            var v=new DrawingVisual();
            using(var dc=v.RenderOpen()){
                dc.DrawRoundedRectangle(new SolidColorBrush((Color)ColorConverter.ConvertFromString(Colors[i])),null,new Rect(0,0,64,64),15,15);
                dc.DrawGeometry(Brushes.White,null,Geometry.Parse(Shapes[i]));
            }
            var pic=new RenderTargetBitmap(64,64,96,96,PixelFormats.Pbgra32);pic.Render(v);pic.Freeze();return pic;
        }
        static void Assert(bool ok,string label){
            if(!ok)throw new Exception("FAILED "+label);
            Console.WriteLine("OK "+(++passed)+" "+label);
        }
        static Entry Row(int id,int source,string suffix,string status) {
            string name=Names[id]+suffix;
            string file=@"C:\Demo\"+Files[id]+@"\"+Files[id]+".exe";
            string origin=source==0?@"HKCU\Software\Microsoft\Windows\CurrentVersion\Run  /  "+Files[id]:"示例配置  /  "+name;
            var entry=Entry.Create(source,"demo/"+name,name,status,source==3?"延迟启动":"用户登录时",
                origin,source==3?"所有用户":"当前用户","\""+file+"\" --background",file,"模拟入口，仅用于演示");
            entry.GroupKey="demo."+id;
            entry.Product=entry.Group=Names[id];entry.Company=Names[id].Substring(0,2)+"科技（示例）";
            entry.Version="2.0.1";entry.Status="文件存在";
            entry.First=entry.Changed="2026-06-01 09:00:00";
            return entry;
        }
        static Snapshot Model(){
            var s=new Snapshot{LastScan=new DateTime(2026,6,30,14,32,8),LastFull="2026-06-30 14:32:08",Reason="手动复核"};
            for(int i=0;i<Names.Length;i++){
                int source=new[]{0,0,0,0,0,0,1,5,1,0,5,0}[i];
                s.Items.Add(Row(i,source,"",i==7||i==10?Util.Disabled:i==9?Util.Conditional:Util.On));
            }
            s.Items.Add(Row(1,2," 更新检查",Util.Conditional));
            s.Items.Add(Row(0,3," 后台服务",Util.On));
            s.Items.Add(Row(10,2," 登录任务",Util.Disabled));
            s.Items.Add(Row(3,8," 右键菜单",Util.Listed));
            for(int n=0;n<10;n++){
                s.Reports.Add(new Coverage{Source=Util.Sources[n],Last=s.LastFull,Count=s.Items.Count(x=>x.Source==Util.Sources[n]),
                    Timing=n==0||n==1?"部分事件 + 复核":"定期复核",Note=n==2?"查看已登记的开机、登录及事件触发任务，纯定时任务不计入。":"示例来源",
                    Partial=n==2,Issue=n==2?"普通权限仅能枚举本账户可访问的任务，受保护任务可能缺失。":""});
            }
            for(int i=0;i<5;i++){
                var current=s.Items[new[]{1,2,3,7,11}[i]];
                var old=current.Copy();if(i==0)old.State=Util.Disabled;
                if(i==4)old=Row(11,2," 旧版更新任务",Util.Conditional);
                if(i==2)old.File=@"C:\Demo\AudioBay\Player.exe";
                if(i==2)old.Command="\""+old.File+"\" --background";
                if(i==3)old.State=Util.On;
                s.Log.Add(new Change{Seq=5-i,Kind=new[]{"重新启用","新增","变更","已禁用","移除"}[i],
                    Before=i==1?null:old,After=i==4?null:current,
                    At=s.LastScan.AddMinutes(-i*37).ToString("yyyy-MM-dd HH:mm:ss",CultureInfo.InvariantCulture),
                    Reason="变化通知",Fields=new[]{"由已禁用改为已启用","首次发现此入口","目标路径","由已启用改为已禁用","本次复核未再发现此入口"}[i]});
            }
            return s;
        }
        static void Pump() {
            var f=new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(()=>f.Continue=false));
            Dispatcher.PushFrame(f);
        }
        static void Save(BitmapSource pic,string name) {
            var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(pic));
            using(var stream=File.Create(Path.Combine(folder,name+".png")))enc.Save(stream);
        }
        static void Capture(Dashboard w,string name,int width=1230,int height=791){
            w.RenderFixtureIcons(e=>DrawIcon(Array.IndexOf(Names,e.Group)));
            var root=w.Root;root.Measure(new Size(width,height));root.Arrange(new Rect(0,0,width,height));
            root.UpdateLayout();Pump();root.UpdateLayout();Pump();
            var image=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);image.Render(root);
            image.Freeze();var view=new DrawingVisual();
            using(var dc=view.RenderOpen()){
                dc.DrawImage(image,new Rect(0,0,width,height));
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(231,239,251)),null,new Rect(0,height,width,34));
                var label=new FormattedText("界面演示    ·    所有应用、入口和使用次数均为模拟数据",
                    CultureInfo.GetCultureInfo("zh-CN"),FlowDirection.LeftToRight,new Typeface("Microsoft YaHei UI"),13,
                    new SolidColorBrush(Color.FromRgb(59,95,155)),1.0);
                dc.DrawText(label,new Point(18,height+7));
            }
            var output=new RenderTargetBitmap(width,height+34,96,96,PixelFormats.Pbgra32);output.Render(view);
            Save(output,name);Assert(root.ActualWidth==width && root.ActualHeight==height,name+" rendered");
        }
        static void CheckOrder(Dashboard w,UsageView use,bool ascending){
            var numbers=w.Rows.Items.Cast<Line>().Select(x=>use.Count(x.Key,use.Days)).ToArray();
            bool complete=numbers.Length==Names.Length&&numbers.All(x=>x.HasValue);
            var sorted=ascending?numbers.OrderBy(x=>x):numbers.OrderByDescending(x=>x);
            Assert(complete&&numbers.SequenceEqual(sorted)&&w.Rows.SelectedIndex==0,"correct "+use.Days+" day order "+use.Sort);
            Assert(w.Rows.Items.Cast<Line>().All(x=>x.Category==use.Label(x.Key,use.Days)),"displayed count matches period");
        }
        [STAThread] public static int Main(){
            folder=Path.GetFullPath(@"tests\previews");Directory.CreateDirectory(folder);
            var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
            using(var icon=new System.Drawing.Icon(@"src\Guard.ico",64,64)){
                var w=new Dashboard(icon,true);w.Content=null;
                Save((BitmapSource)w.Icon,"guard");
                var s=Model();w.Display(s);
                var view=new UsageView{Enabled=true,Observed7=7,Observed30=30,Days=7,FirstDate="2026-06-01"};
                for(int i=0;i<Names.Length;i++){view.Week["demo."+i]=Weeks[i];view.Month["demo."+i]=Months[i];}
                w.SetOrdering=(days,sort)=>{view.Days=days;view.Sort=sort;w.ApplyUsage(view,true);};
                w.SwitchUsage=()=>{view.Enabled=!view.Enabled;w.ApplyUsage(view,true);};
                w.Navigate(1);Assert(w.ToggleUsage.Content.ToString()=="开启统计"&&w.UsageMessage.Contains("默认关闭"),"first run clearly labels optional use");
                w.ApplyUsage(view,false);
                w.Navigate(0);w.SelectEntry(s.Items[1].Id);Capture(w,"inventory");
                Assert(w.Count==16,"all entry types kept");
                w.Navigate(1);Capture(w,"frequency");CheckOrder(w,view,false);
                Assert(w.Mode.Content.ToString().Contains("高到低"),"initial sort label");
                w.SetPeriod(7,FrequencySort.Low);CheckOrder(w,view,true);Capture(w,"compact",990,630);
                w.SetPeriod(30,FrequencySort.High);CheckOrder(w,view,false);
                w.SetPeriod(30,FrequencySort.Low);CheckOrder(w,view,true);
                w.SetPeriod(7,FrequencySort.Original);Assert(w.Count==Names.Length,"original grouping");
                w.ToggleUsage.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Assert(!view.Enabled&&w.ToggleUsage.Content.ToString()=="开启统计","pause");
                w.ToggleUsage.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Assert(view.Enabled,"resume");
                w.TestFilter(Names[0],"","");Assert(w.Count==1,"filter preserves group");
                w.Navigate(2);Capture(w,"changes");Assert(w.Count==5,"all change types");
                w.Navigate(3);w.Pick(2);Capture(w,"coverage",1230,885);Assert(w.Count==10,"ten source types");
                w.AllowClose=true;w.Close();
            }
            app.Shutdown();Console.WriteLine("PASS "+passed);return 0;
        }
    }
}
