using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Threading;
using System.Windows.Data;
using System.Windows.Interop;
using System.Threading;
using Microsoft.Win32;
using H=System.Windows.HorizontalAlignment;
using V=System.Windows.VerticalAlignment;
using R=System.Windows.Controls.RowDefinition;
namespace StartupGuard {
internal sealed partial class Line : System.ComponentModel.INotifyPropertyChanged {
    public string Key{get;set;}public string Title{get;set;}public string Sub{get;set;}public string Category{get;set;}
    public string Badge{get;set;}public Brush Color{get;set;}public Brush Tint{get;set;}public string Symbol{get;set;}
    public Entry Item;public List<Entry> Group;public Change Change;public Coverage Report;
}
internal sealed partial class Dashboard:Window {
    const string Ink="#192C47",Mut="#5E728D",Blue="#225CCA",LineColor="#E0E7F1",Pale="#EDF4FF",Green="#00775F",Amber="#9A5511",Mint="#E3F6EF",Orange="#FFF2DC",Paper="#FFFFFF",Neutral="#EFF3F8",Bg="#F4F7FC";
    static readonly string[] Titles={"启动清单","按软件查看","变更记录","扫描范围"};
    static readonly string[] Descs={"查看 Windows 启动配置和按需加载项","将同一产品的启动入口放在一起","对比本机前后两次检测到的配置","核对每个来源的可见范围与最近读取结果"};
    static readonly string[] Icons={"\uE8FD","\uE71D","\uE81C","\uE9D9"};
    static readonly Dictionary<string,Brush> brushes=new Dictionary<string,Brush>();
    internal Grid Root;
    public Action RequestRefresh,SwitchAlerts;public bool Alerts=true,AllowClose;
    Snapshot data=new Snapshot();int page;string query="",cat="",state="",date="",focusedId="";
    ListBox list;TextBox search;TextBlock headline,sub,caption,empty,footer,monitor,last,help;
    Grid body,primary,metrics,filters;ScrollViewer inspector;StackPanel fields;
    Button refresh,alerts,sourcePicker,statePicker,reset;Button[] nav=new Button[4];
    Border warning;TextBlock warningText;int version;bool updating,working=true;bool hideSolo;
    CheckBox hideMicrosoft,appsFirst;
    DispatcherTimer debounce;ColumnDefinition rail,detailColumn;
    internal int Page{get{return page;}}
    internal int Count{get{return list.Items.Count;}}
    static Brush B(string hex){
        Brush b;if(!brushes.TryGetValue(hex,out b)){b=(Brush)new BrushConverter().ConvertFromString(hex);b.Freeze();brushes[hex]=b;}return b;
    }
    static T At<T>(Panel p,T t,int row=0,int col=0)where T:UIElement{p.Children.Add(t);Grid.SetRow(t,row);Grid.SetColumn(t,col);return t;}
    static Grid G(string rows="",string cols=""){
        var g=new Grid();foreach(var x in rows.Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries))g.RowDefinitions.Add(new R{Height=Len(x)});
        foreach(var x in cols.Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries))g.ColumnDefinitions.Add(new ColumnDefinition{Width=Len(x)});return g;
    }
    static GridLength Len(string s){return s=="a"?GridLength.Auto:s=="*"?new GridLength(1,GridUnitType.Star):new GridLength(Double.Parse(s));}
    static Thickness T(double l,double t=0,double r=0,double b=0){return new Thickness(l,t,r,b);}
    static TextBlock Text(string t,double size=14,string color=Ink,bool strong=false){
        return new TextBlock{Text=t,FontSize=size,Foreground=B(color),FontWeight=strong?FontWeights.SemiBold:FontWeights.Normal,
            TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=V.Center};
    }
    static TextBlock Glyph(string icon,double size=17,string color=Mut){
        var t=Text(icon,size,color);t.FontFamily=new FontFamily("Segoe MDL2 Assets");return t;
    }
    static StackPanel Stack(bool horizontal=false){return new StackPanel{Orientation=horizontal?Orientation.Horizontal:Orientation.Vertical};}
    static Border Box(string color=Paper,double radius=12,bool stroke=true){
        return new Border{CornerRadius=new CornerRadius(radius),Background=B(color),BorderBrush=B(LineColor),BorderThickness=new Thickness(stroke?1:0),ClipToBounds=true};
    }
    static ControlTemplate buttonTemplate=(ControlTemplate)XamlReader.Parse(@"<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Button'>
        <Border x:Name='tile' CornerRadius='8' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='{TemplateBinding BorderThickness}' Background='{TemplateBinding Background}' Padding='{TemplateBinding Padding}'><Grid><ContentPresenter VerticalAlignment='Center' HorizontalAlignment='{TemplateBinding HorizontalContentAlignment}'/><Border x:Name='ink' IsHitTestVisible='False' Margin='-5,-4' CornerRadius='6'/></Grid></Border>
        <ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='ink' Property='Background' Value='#122769D9'/></Trigger>
        <Trigger Property='IsPressed' Value='True'><Setter TargetName='ink' Property='Background' Value='#252769D9'/></Trigger>
        <Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='tile' Property='BorderBrush' Value='#6294EC'/></Trigger>
        <Trigger Property='IsEnabled' Value='False'><Setter Property='Opacity' Value='0.54'/></Trigger></ControlTemplate.Triggers></ControlTemplate>");
    static Button Btn(string name,Action run,string icon="",bool solid=false){
        var btn=new Button{Content=name,Background=B(solid?Blue:Paper),Foreground=B(solid?Paper:Ink),Cursor=Cursors.Hand,
            BorderThickness=new Thickness(1),BorderBrush=B(solid?Blue:LineColor),Height=37,Padding=T(13,0,13),Template=buttonTemplate,FontSize=13.5};
        if(icon!=""){
            var inner=Stack(true);var g=At(inner,Glyph(icon,15,solid?Paper:Blue));g.Margin=T(0,0,8);At(inner,Text(name,13.5,solid?Paper:Ink,true));btn.Content=inner;
        }
        btn.Click+=(s,e)=>run();System.Windows.Automation.AutomationProperties.SetName(btn,name);return btn;
    }
    static Button Flat(string name,Action run){
        var b=Btn(name,run);b.BorderBrush=Brushes.Transparent;b.Background=Brushes.Transparent;b.Foreground=B(Blue);b.Padding=T(7,0,7);b.Height=31;return b;
    }
    public Dashboard(System.Drawing.Icon icon,bool showAlerts){
        Title="启动哨兵";FontFamily=new FontFamily("Microsoft YaHei UI");FontSize=14;UseLayoutRounding=true;
        SnapsToDevicePixels=true;Background=B(Bg);WindowStartupLocation=WindowStartupLocation.CenterScreen;
        var area=SystemParameters.WorkArea;Width=Math.Min(1320,area.Width);Height=Math.Min(856,area.Height);
        MinWidth=Math.Min(990,area.Width);MinHeight=Math.Min(630,area.Height);
        Icon=Imaging.CreateBitmapSourceFromHIcon(icon.Handle,Int32Rect.Empty,BitmapSizeOptions.FromWidthAndHeight(64,64));
        TextOptions.SetTextFormattingMode(this,TextFormattingMode.Display);Alerts=showAlerts;
        Root=G("","184 *");rail=Root.ColumnDefinitions[0];Root.Background=B(Bg);Root.SetValue(System.Windows.Documents.TextElement.FontFamilyProperty,FontFamily);
        Content=Root;BuildRail();BuildContent();StyleNavigation();
        debounce=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(140)};debounce.Tick+=(s,e)=>{debounce.Stop();query=search.Text.Trim();Populate();};
        search.TextChanged+=(s,e)=>{help.Visibility=String.IsNullOrEmpty(search.Text)?Visibility.Visible:Visibility.Collapsed;debounce.Stop();debounce.Start();};
        Closing+=(s,e)=>{if(!AllowClose){e.Cancel=true;Hide();}};
        PreviewKeyDown+=(s,e)=>{if(e.Key==Key.F5){DoRefresh();e.Handled=true;}else if(e.Key==Key.F&&Keyboard.Modifiers==ModifierKeys.Control){search.Focus();search.SelectAll();e.Handled=true;}else if(e.Key==Key.Escape){if(query!=""||cat!=""||state!="")Clear();else Hide();e.Handled=true;}};
        Root.SizeChanged+=(s,e)=>Resize(e.NewSize.Width);
        SetBusy(true);Populate();
    }
    void Resize(double w){
        bool compact=w<1150;rail.Width=Len(compact?"155":"184");detailColumn.Width=Len(w<1080?"276":compact?"303":"350");
        primary.Margin=compact?T(14,14,14,12):T(24,21,24,18);
        if(sub!=null)sub.Visibility=w<1020?Visibility.Collapsed:Visibility.Visible;
    }
    void BuildRail(){
        var side=At(Root,Box(Paper,0));side.BorderThickness=T(0,0,1);var s=G("a a * a a a a");side.Child=s;
        var brand=At(s,Stack(true));brand.Margin=T(17,26,0,36);
        At(brand,new Image{Source=Icon,Width=36,Height=36});
        var label=At(brand,Stack());label.Margin=T(10,-2);At(label,Text("启动哨兵",18,Ink,true));At(label,Text("StartupGuard",11.5,Mut));
        var items=At(s,Stack(),1);items.Margin=T(11,0,11);
        for(int i=0;i<nav.Length;i++){int n=i;var b=At(items,Btn(Titles[i],()=>Navigate(n)));b.HorizontalContentAlignment=H.Left;b.Height=45;b.Margin=T(0,0,0,7);b.Padding=T(13);nav[i]=b;}
        var tray=At(s,Stack(),3);tray.Margin=T(19,0,10,12);var head=At(tray,Stack(true));
        var dot=At(head,Box("#0FAD84",5,false));dot.Width=9;dot.Height=9;dot.Margin=T(0,1,8);
        monitor=At(head,Text("正在读取",13,Green,true));last=At(tray,Text("正在建立清单",12,Mut));last.Margin=T(0,6);
        alerts=At(s,Flat("",()=>{if(SwitchAlerts!=null)SwitchAlerts();}),4);alerts.Margin=T(10,3,10,5);alerts.HorizontalContentAlignment=H.Left;AlertLabel();
        var bottom=At(s,Stack(),5);bottom.Margin=T(17,7,14,17);
        var sep=At(bottom,Box(LineColor,0,false));sep.Height=1;sep.Margin=T(0,0,0,15);
        At(bottom,Text("本地只读   ·   "+Portable.Version,12.5,Mut,true));var t=At(bottom,Text("关闭窗口后继续监控",11.5,Mut));t.Margin=T(0,6);
    }
    public void AlertLabel(){
        var st=Stack(true);var g=At(st,Glyph(Alerts?"\uE7E7":"\uE7ED",15,Alerts?Blue:Mut));g.Margin=T(0,0,7);At(st,Text(Alerts?"变更提醒已开":"变更提醒已关",12.5,Alerts?Blue:Mut));alerts.Content=st;alerts.ToolTip="仅切换本程序的托盘提醒，继续记录变化";
    }
    void StyleNavigation(){
        for(int i=0;i<nav.Length;i++){var b=nav[i];bool active=i==page;var p=Stack(true);string color=active?Blue:Mut;
            var g=At(p,Glyph(Icons[i],17,color));g.Margin=T(0,0,11);At(p,Text(Titles[i],14,color,active));
            b.Content=p;b.Background=B(active?Pale:Paper);b.BorderBrush=Brushes.Transparent;}
    }
    void BuildContent(){
        primary=At(Root,G("a a a a * a"),0,1);primary.Margin=T(24,21,24,18);
        var top=At(primary,G("","* a a"));var titles=At(top,Stack());headline=At(titles,Text(Titles[0],25,Ink,true));sub=At(titles,Text(Descs[0],13,Mut));sub.Margin=T(1,5,0,0);
        BuildFrequencyBar(top);
        refresh=At(top,Btn("立即扫描",DoRefresh,"\uE72C",true),0,2);refresh.VerticalAlignment=V.Center;refresh.ToolTip="重新扫描全部来源  F5";
        warning=At(primary,Box(Orange,8,false),1);warning.Margin=T(0,12);warning.Padding=T(12,7,12,7);warning.Visibility=Visibility.Collapsed;
        warningText=Text("",13,Amber);warningText.TextWrapping=TextWrapping.Wrap;warning.Child=warningText;
        metrics=At(primary,G("","* * * *"),2);metrics.Margin=T(0,17,0,16);
        filters=At(primary,G("","* a a a"),3);filters.Margin=T(0,0,0,13);
        var field=At(filters,Box(Paper,8));field.Height=39;var fg=G("","38 *");field.Child=fg;
        var mag=At(fg,Glyph("\uE721",15));mag.HorizontalAlignment=H.Center;
        help=At(fg,Text("搜索名称、发布者或路径",13.5,"#708399"),0,1);help.IsHitTestVisible=false;
        search=At(fg,new TextBox{Background=Brushes.Transparent,BorderThickness=new Thickness(0),FontSize=13.5,VerticalContentAlignment=V.Center,Foreground=B(Ink),Margin=T(0,0,8),Padding=new Thickness(0)},0,1);
        System.Windows.Automation.AutomationProperties.SetName(search,"搜索清单");
        sourcePicker=At(filters,Btn("全部来源",()=>Popup(sourcePicker,Util.Sources,"全部来源",v=>{cat=v;Populate();})),0,1);
        statePicker=At(filters,Btn("全部状态",StateMenu),0,2);
        foreach(var button in new[]{sourcePicker,statePicker}){button.Margin=T(10);button.Height=39;button.MinWidth=105;}
        reset=At(filters,Flat("重置",Clear),0,3);reset.Margin=T(6);
        body=At(primary,G("","* 14 350"),4);detailColumn=body.ColumnDefinitions[2];
        var panel=At(body,Box());var shell=G("45 *");panel.Child=shell;
        var strip=At(shell,G("","* a a"));
        caption=At(strip,Text("启动入口",13.5,Ink,true));caption.Margin=T(17,0,10);
        appsFirst=At(strip,new CheckBox{Content="应用优先",IsChecked=true,FontSize=12.5,Foreground=B(Mut),VerticalAlignment=V.Center,VerticalContentAlignment=V.Center,Margin=T(2,0,12),Cursor=Cursors.Hand,ToolTip="优先排列注册表、启动文件夹和打包应用中的软件。取消后按关联入口数量排序。"},0,1);
        appsFirst.Click+=(s,e)=>{list.SelectedIndex=-1;Populate();};
        hideMicrosoft=At(strip,new CheckBox{Content="隐藏微软项",FontSize=12.5,Foreground=B(Mut),VerticalAlignment=V.Center,VerticalContentAlignment=V.Center,Margin=T(3,0,14),Cursor=Cursors.Hand,ToolTip="根据文件公司信息过滤。缺少公司信息的入口仍显示。仅影响列表，不影响监控和记录。"},0,2);
        hideMicrosoft.Click+=(s,e)=>Populate();
        var sep=At(shell,Box(LineColor,0,false));sep.Height=1;sep.VerticalAlignment=V.Bottom;
        list=At(shell,new ListBox{BorderThickness=new Thickness(0),Background=Brushes.Transparent,HorizontalContentAlignment=H.Stretch,Padding=T(0,0,0,3)},1);
        list.ItemTemplate=(DataTemplate)XamlReader.Parse(RowTemplate);list.ItemContainerStyle=(Style)XamlReader.Parse(RowStyle);
        ScrollViewer.SetCanContentScroll(list,true);ScrollViewer.SetHorizontalScrollBarVisibility(list,ScrollBarVisibility.Disabled);
        VirtualizingPanel.SetIsVirtualizing(list,true);VirtualizingPanel.SetVirtualizationMode(list,VirtualizationMode.Recycling);
        list.SelectionChanged+=(s,e)=>{if(!updating)Details();};
        list.MouseDoubleClick+=(s,e)=>{var line=list.SelectedItem as Line;if(line!=null&&line.Report!=null){Navigate(0);cat=line.Report.Source;Populate();}};
        empty=At(shell,Text("",14,Mut),1);empty.TextWrapping=TextWrapping.Wrap;empty.HorizontalAlignment=H.Center;empty.Margin=new Thickness(20);empty.TextAlignment=TextAlignment.Center;empty.IsHitTestVisible=false;
        var outline=At(body,Box(),0,2);inspector=new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Padding=T(17,17,15,16)};outline.Child=inspector;
        fields=Stack();inspector.Content=fields;
        footer=At(primary,Text("",12.5,Mut),5);footer.Margin=T(1,12,0,0);
    }
    const string RowStyle=@"<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='ListBoxItem'>
      <Setter Property='Padding' Value='0'/><Setter Property='HorizontalContentAlignment' Value='Stretch'/><Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ListBoxItem'>
      <Border x:Name='row' Background='Transparent' BorderBrush='#EEF1F6' BorderThickness='0,0,0,1'><Grid><Border x:Name='stripe' Width='3' HorizontalAlignment='Left' Margin='0,9' CornerRadius='1'/><ContentPresenter/></Grid></Border>
      <ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='row' Property='Background' Value='#F4F8FF'/></Trigger><Trigger Property='IsSelected' Value='True'><Setter TargetName='stripe' Property='Background' Value='#2B65DC'/><Setter TargetName='row' Property='Background' Value='#EAF2FF'/></Trigger></ControlTemplate.Triggers>
      </ControlTemplate></Setter.Value></Setter></Style>";
    const string RowTemplate=@"<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>
       <Grid Height='65' Margin='15,0,13,0'><Grid.ColumnDefinitions><ColumnDefinition Width='42'/><ColumnDefinition Width='*'/><ColumnDefinition Width='0.54*' MaxWidth='134'/><ColumnDefinition Width='83'/></Grid.ColumnDefinitions>
       <Grid Width='32' Height='32' HorizontalAlignment='Left' VerticalAlignment='Center' ToolTip='{Binding Title}'>
         <Border x:Name='placeholder' Visibility='Collapsed' Background='{Binding Tint}' CornerRadius='8'><TextBlock FontFamily='Segoe MDL2 Assets' FontSize='16' Foreground='{Binding Color}' HorizontalAlignment='Center' VerticalAlignment='Center' Text='{Binding Symbol}'/></Border>
         <Image Source='{Binding AppIcon, Mode=OneWay}' Width='32' Height='32' Stretch='Uniform' RenderOptions.BitmapScalingMode='HighQuality' SnapsToDevicePixels='True'/>
       </Grid>
       <StackPanel Grid.Column='1' VerticalAlignment='Center' Margin='0,0,10,0'><TextBlock Text='{Binding Title}' FontWeight='SemiBold' FontSize='14' TextTrimming='CharacterEllipsis' Foreground='#182B46' ToolTip='{Binding Title}'/><TextBlock Text='{Binding Sub}' Foreground='#60728A' FontSize='12' Margin='0,3,0,0' TextTrimming='CharacterEllipsis' ToolTip='{Binding Sub}'/></StackPanel>
       <TextBlock x:Name='value' Grid.Column='2' VerticalAlignment='Center' FontSize='12.5' Foreground='#4D617C' Text='{Binding Category}' TextTrimming='CharacterEllipsis' ToolTip='{Binding Category}'/>
       <Border Grid.Column='3' Padding='9,4' Background='{Binding Tint}' HorizontalAlignment='Right' VerticalAlignment='Center' CornerRadius='6'><TextBlock Foreground='{Binding Color}' FontSize='12.5' Text='{Binding Badge}'/></Border></Grid>
       <DataTemplate.Triggers>
       <DataTrigger Binding='{Binding AppIcon, Mode=OneWay}' Value='{x:Null}'><Setter TargetName='placeholder' Property='Visibility' Value='Visible'/></DataTrigger>
       <DataTrigger Binding='{Binding HasUse}' Value='True'><Setter TargetName='value' Property='FontSize' Value='14'/><Setter TargetName='value' Property='FontWeight' Value='SemiBold'/><Setter TargetName='value' Property='Foreground' Value='#2058BB'/></DataTrigger>
       </DataTemplate.Triggers>
    </DataTemplate>";
}
}
