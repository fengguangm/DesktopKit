using A=System.Windows.Media.Animation;
using S=System.Windows.Shapes;
using W=System.Windows;
using C=System.Windows.Controls;
using M=System.Windows.Media;
using I=System.Windows.Input;
using System.Windows.Automation;
using System.Windows.Interop;
using System.Runtime.InteropServices;

namespace DesktopKit;

internal sealed partial class Dashboard:W.Window
{
    readonly HostWindow host;
    readonly M.RotateTransform rotor=new(0,100,62);
    readonly M.DrawingImage[] pictures;
    sealed record Tile(Slot Slot,C.Button Card,C.Grid Badge,C.TextBlock Label,S.Rectangle Rim,S.Path Icon);
    readonly List<Tile> items=new();
    static readonly string[] captions=["冻结画面，框选复制或另存","隐藏背景与顶部分隔线","独立或联动，显卡只读"];
    C.TextBlock? backgroundValue,restartValue;
    Slot? current;
    bool finished;
    [DllImport("dwmapi.dll")]static extern int DwmSetWindowAttribute(nint h,int key,ref int preference,int size);
    public Dashboard(HostWindow owner,System.Drawing.Icon icon){
        host=owner;
        InitializeComponent();
        VersionText.Text="v"+typeof(Dashboard).Assembly.GetName().Version!.ToString(2);
        pictures=[ModuleArt.Make(0),ModuleArt.Make(1),ModuleArt.Make(2,rotor)];
        Icon=Imaging.CreateBitmapSourceFromHIcon(icon.Handle,W.Int32Rect.Empty,System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
        System.Windows.Forms.Integration.ElementHost.EnableModelessKeyboardInterop(this);
        var area=W.SystemParameters.WorkArea;
        double scale=Math.Min(1,Math.Min((area.Width-12)/922,(area.Height-16)/552));
        if(scale>0){Width=922*scale;Height=552*scale;}
        SourceInitialized+=(_,_)=>{
            int pref=2;
            DwmSetWindowAttribute(new WindowInteropHelper(this).Handle,33,ref pref,4);
        };
        Closing+=(_,e)=>{if(!finished){e.Cancel=true;Hide();}};
        PreviewKeyDown+=(_,e)=>{
            if(e.Key!=I.Key.Escape)return;
            if(current!=null)ShowHome();else Hide();
            e.Handled=true;
        };
        for(int i=0;i<host.Modules.Slots.Length;i++)MakeCard(i,host.Modules.Slots[i]);
        Activated+=(_,_)=>RefreshStatus();
        ShowHome();
    }
    static C.TextBlock Txt(string title,double size,string hex,bool bold=false)=>new(){
        FontSize=size,Foreground=ModuleArt.Paint(hex),Text=title,
        FontWeight=bold?W.FontWeights.DemiBold:W.FontWeights.Normal,
        VerticalAlignment=W.VerticalAlignment.Center
    };
    static M.Effects.DropShadowEffect Shadow(string color,double blur,double alpha,double depth=0)=>new(){
        Color=ModuleArt.C(color),BlurRadius=blur,Opacity=alpha,Direction=270,ShadowDepth=depth};
    static W.Thickness Pad(double l,double t=0,double r=0,double b=0)=>new(l,t,r,b);
    static C.Border Stripe(string color,int height)=>new(){Background=ModuleArt.Paint(color),Width=3,Height=height,
        CornerRadius=new(0,3,3,0),HorizontalAlignment=W.HorizontalAlignment.Left,Effect=Shadow(color,10,.85)};
    void MakeCard(int i,Slot slot){
        int art=slot.Info.Id switch{"capture"=>0,"taskbar"=>1,"fans"=>2,_=>-1};
        var accent=art<0?"#78B6FF":ModuleArt.Accents[art];
        var move=new M.TranslateTransform();
        var card=new C.Button{Style=(W.Style)Resources["Module"],Width=196,Height=168,RenderTransform=move};
        var body=new C.Grid();
        var shade=new C.Border{CornerRadius=new(14),Background=ModuleArt.Paint("#101B2D"),Margin=Pad(0,2,0,-2),Effect=Shadow("#000000",28,.55,10)};
        var glow=new C.Border{CornerRadius=new(14),Background=ModuleArt.Paint(accent),Opacity=0,Effect=Shadow(accent,26,.85,7)};
        body.Children.Add(shade);body.Children.Add(glow);
        var frame=new C.Border{Background=ModuleArt.Back(Math.Max(art,0)),BorderThickness=new(1),CornerRadius=new(14),BorderBrush=ModuleArt.Paint("#A0BEEB",.16)};
        body.Children.Add(frame);
        body.Children.Add(new C.Border{CornerRadius=new(14),BorderThickness=new(0,1,0,0),BorderBrush=ModuleArt.Paint("#FFFFFF",.075)});
        if(art>=0)body.Children.Add(new C.Image{Source=pictures[art],Width=136,Height=102,Margin=Pad(0,2),VerticalAlignment=W.VerticalAlignment.Top});
        var go=new C.Border{Width=24,Height=24,Margin=Pad(0,10,10),HorizontalAlignment=W.HorizontalAlignment.Right,VerticalAlignment=W.VerticalAlignment.Top,
            CornerRadius=new(12),Background=ModuleArt.Paint("#FFFFFF",.04),BorderThickness=new(1),BorderBrush=ModuleArt.Paint(accent,.25),
            Child=new S.Path{Stroke=ModuleArt.Paint(accent,.7),StrokeThickness=1.3,Data=M.Geometry.Parse("M0 0L4 4 0 8"),HorizontalAlignment=W.HorizontalAlignment.Center,VerticalAlignment=W.VerticalAlignment.Center}};
        body.Children.Add(go);
        var lower=new C.Grid{Height=64,VerticalAlignment=W.VerticalAlignment.Bottom};
        var band=new C.Border{CornerRadius=new(0,0,14,14),Background=ModuleArt.Band(accent),BorderThickness=new(0,1,0,0),BorderBrush=ModuleArt.Paint(accent,.38)};
        lower.Children.Add(band);
        var bar=Stripe(accent,18);bar.Margin=Pad(0,14);bar.VerticalAlignment=W.VerticalAlignment.Top;lower.Children.Add(bar);
        var name=Txt(slot.Info.Name,16,"#FFFFFF",true);
        name.Margin=Pad(16,0,0,20);lower.Children.Add(name);
        var caption=Txt(art>=0?captions[art]:slot.Info.Description,11.5,"#C6D3E6");caption.Margin=Pad(16,27,9);
        caption.TextTrimming=W.TextTrimming.CharacterEllipsis;lower.Children.Add(caption);
        var badge=new C.Grid{Height=20,Margin=Pad(0,0,10,20),HorizontalAlignment=W.HorizontalAlignment.Right};
        var rim=new S.Rectangle{RadiusX=10,RadiusY=10,StrokeThickness=1};badge.Children.Add(rim);
        var icon=new S.Path{Stretch=M.Stretch.Uniform,Width=10,Height=10,VerticalAlignment=W.VerticalAlignment.Center,StrokeThickness=1.1};
        var line=new C.StackPanel{Orientation=C.Orientation.Horizontal,Margin=Pad(7,0,7)};
        var label=Txt("",11.5,"#B4C3D8");label.Margin=Pad(4);
        line.Children.Add(icon);line.Children.Add(label);badge.Children.Add(line);lower.Children.Add(badge);
        body.Children.Add(lower);card.Content=body;
        var tile=new Tile(slot,card,badge,label,rim,icon);
        void Motion(){
            bool visible=card.IsVisible;
            bool over=visible&&card.IsMouseOver;
            bool animate=visible&&W.SystemParameters.ClientAreaAnimation;
            double y=over?(card.IsPressed?-1:-3):0;
            move.BeginAnimation(M.TranslateTransform.YProperty,animate?new A.DoubleAnimation(y,TimeSpan.FromMilliseconds(160)):null);
            if(!animate)move.Y=y;
            glow.Opacity=over?.34:0;
            shade.Effect=over?Shadow("#000000",34,.64,13):Shadow("#000000",28,.55,10);
            frame.BorderBrush=over?ModuleArt.Paint(accent,.42):ModuleArt.Paint("#A0BEEB",.16);
            band.Background=ModuleArt.Band(accent,over);
            go.BorderBrush=ModuleArt.Paint(accent,over?.6:.25);go.Effect=over?Shadow(accent,12,.38):null;
            if(art==2){
                if(animate&&over){
                    if(!rotor.HasAnimatedProperties)rotor.BeginAnimation(M.RotateTransform.AngleProperty,
                        new A.DoubleAnimation(0,360,TimeSpan.FromSeconds(2.6)){RepeatBehavior=A.RepeatBehavior.Forever});
                }else rotor.BeginAnimation(M.RotateTransform.AngleProperty,null);
            }
        }
        card.MouseEnter+=(_,_)=>Motion();card.MouseLeave+=(_,_)=>Motion();
        card.IsVisibleChanged+=(_,_)=>{Motion();UpdateBadge(tile);};
        System.ComponentModel.DependencyPropertyDescriptor.FromProperty(C.Button.IsPressedProperty,typeof(C.Button))
            .AddValueChanged(card,(_,_)=>Motion());
        card.Click+=(_,_)=>Open(slot,art);
        AutomationProperties.SetName(card,slot.Info.Name);
        C.Grid.SetColumn(card,(i%4)*2);C.Grid.SetRow(card,(i/4)*2);Cards.Children.Add(card);items.Add(tile);
    }
    static bool Waiting(Slot s)=>s.Enabled&&!s.NeedsRetry&&s.Failure==""&&
        ((s.Info.Id=="taskbar"&&(s.Summary.StartsWith("正在")||s.Summary.StartsWith("等待")))||
         (s.Info.Id=="fans"&&s.Summary.StartsWith("等待")));
    static bool UpdateBadge(Tile tile){
        var (s,card,group,label,rim,icon)=tile;
        bool fan=s.Info.Id=="fans",pending=Waiting(s),error=s.NeedsRetry||s.Failure!=""||s.Summary=="请打开风扇页检查";
        bool active=(fan?s.Summary=="调速中":s.Enabled)&&!pending&&!error;
        string text=error?"需要检查":pending?"正在连接":active?(fan?"调速中":"运行中"):
            !fan?"已关闭":!s.Enabled||s.Summary=="按需打开"?"按需打开":s.Summary=="预览中"?"预览中":"仅监测";
        bool off=text is "已关闭" or "按需打开",preview=text=="预览中",watch=text=="仅监测";
        string color=error?"#FF9466":active?"#45E0B2":off?"#8597B1":"#78B6FF";
        group.ToolTip=s.Summary;AutomationProperties.SetHelpText(card,s.Summary);
        if(label.Text!=text){
            label.Text=text;label.Foreground=ModuleArt.Paint(error?"#FFC398":active?"#9DF4DC":off?"#B4C3D8":"#BADBFF");
            rim.Stroke=ModuleArt.Paint(color,preview?.72:.30);rim.Fill=ModuleArt.Paint(color,off||preview?0:.105);
            rim.StrokeDashArray=preview?new M.DoubleCollection{3,2}:null;
            icon.Visibility=preview?W.Visibility.Collapsed:W.Visibility.Visible;label.Margin=Pad(preview?0:4);
            icon.Data=watch?M.Geometry.Parse("M1 6Q7 -2 13 6Q7 14 1 6Z M5 6A2 2 0 1 1 9 6A2 2 0 1 1 5 6Z"):new M.EllipseGeometry(new W.Point(4,4),3,3);
            icon.Width=icon.Height=watch?11:7;icon.Stroke=ModuleArt.Paint(color);icon.Fill=watch||off?null:ModuleArt.Paint(color);
            icon.Effect=off||watch?null:Shadow(color,10,.9);
        }
        icon.BeginAnimation(OpacityProperty,pending&&card.IsVisible&&W.SystemParameters.ClientAreaAnimation?
            new A.DoubleAnimation(1,.25,TimeSpan.FromSeconds(.6)){AutoReverse=true,RepeatBehavior=A.RepeatBehavior.Forever}:null);
        return active;
    }
    void Open(Slot slot,int art){
        if(slot.Info.Id=="fans"){
            if(host.Config.Locked){host.OpenConfig();return;}
            host.Run(()=>host.Modules.OpenOnDemand(slot));return;
        }
        current=slot;PageTitle.Margin=Pad(0,2);
        Back.Visibility=Detail.Visibility=W.Visibility.Visible;
        Cards.Visibility=W.Visibility.Collapsed;TitleText.Text=slot.Info.Name;
        bool capture=slot.Info.Id=="capture";
        string accent=art<0?"#78B6FF":ModuleArt.Accents[art];
        DetailBand.Background=ModuleArt.Band(accent);DetailBand.BorderBrush=ModuleArt.Paint(accent,.35);
        DetailBar.Background=ModuleArt.Paint(accent);DetailBar.Effect=Shadow(accent,10,.8);
        DetailVisual.Background=new M.RadialGradientBrush(ModuleArt.Tint(accent,.16),ModuleArt.Tint(accent,0)){RadiusX=.48,RadiusY=.35};
        Art.Source=art<0?null:pictures[art];Details.Children.Clear();
        C.TextBlock Line(string key,string text,bool keys=false){
            var row=new C.Grid{Height=38};
            if(Details.Children.Count>0)row.Children.Add(new C.Border{Height=1,Background=ModuleArt.Paint("#A0BEEB",.07),VerticalAlignment=W.VerticalAlignment.Top});
            row.Children.Add(Txt(key,13,"#C4D3E7"));
            var value=Txt(text,13,"#E4F0FF",true);value.HorizontalAlignment=W.HorizontalAlignment.Right;
            if(!keys)row.Children.Add(value);
            else{
                var caps=new C.StackPanel{Orientation=C.Orientation.Horizontal,HorizontalAlignment=W.HorizontalAlignment.Right};
                foreach(var k in text.Split('+')){
                    if(caps.Children.Count>0){var plus=Txt("+",12,"#8597B1");plus.Margin=Pad(6,0,6);caps.Children.Add(plus);}
                    var cap=new C.Grid{MinWidth=28,Height=26,VerticalAlignment=W.VerticalAlignment.Center};
                    cap.Children.Add(new C.Border{Background=ModuleArt.Paint("#0B1322"),CornerRadius=new(6),RenderTransform=new M.TranslateTransform(0,2),Effect=Shadow("#000000",7,.52,3)});
                    cap.Children.Add(new C.Border{Background=(M.Brush)Resources["Key"],CornerRadius=new(6),BorderBrush=ModuleArt.Paint("#FFFFFF",.16),BorderThickness=new(1)});
                    var input=Txt(k,12,"#F2F7FF",true);input.FontFamily=new("Segoe UI");input.Margin=Pad(7,0,7);input.HorizontalAlignment=W.HorizontalAlignment.Center;
                    cap.Children.Add(input);caps.Children.Add(cap);
                }
                row.Children.Add(caps);
            }
            Details.Children.Add(row);return value;
        }
        backgroundValue=restartValue=null;
        PowerTitle.Text=capture?"全局快捷键 F1":slot.Info.Id=="taskbar"?"任务栏全透明":slot.Info.Name;
        if(capture){
            Line("复制到剪贴板","Ctrl+C",true);Line("另存为 PNG","Ctrl+S",true);Line("取消选区","Esc",true);
        }else if(slot.Info.Id=="taskbar"){
            backgroundValue=Line("背景和顶部分隔线","");Line("图标、时钟和点击区域","保持原样");restartValue=Line("资源管理器重启后","");
        }
        ActionButton.Tag=capture?"primary":"secondary";
        CommandIcon.Data=M.Geometry.Parse(capture?"M1 5V1H5 M9 1H13V5 M13 9V13H9 M5 13H1V9 M5.5 7A1.5 1.5 0 1 1 8.5 7A1.5 1.5 0 1 1 5.5 7Z":"M12 6A5 5 0 1 1 10.5 2.5 M12 0V4H8");
        RefreshStatus();Back.Focus();
    }
    void ShowHome(){
        current=null;PageTitle.Margin=Pad(0,10);TitleText.Text="功能模块";
        Detail.Visibility=Back.Visibility=W.Visibility.Collapsed;Cards.Visibility=W.Visibility.Visible;RefreshStatus();
    }
    public void RefreshStatus(){
        if(finished)return;
        int on=items.Count(UpdateBadge);
        bool locked=host.Config.Locked;
        AutoRun.Tag=host.Startup.IsOn?"on":"off";AutoRun.IsEnabled=!locked&&!host.Startup.Foreign;
        AutoRun.ToolTip=host.Startup.Foreign?"已有同名启动项，保留原设置":host.Startup.DisabledByWindows?"在 Windows 设置中管理":host.Startup.IsOn?host.Timing:"关闭登录启动";
        Config.Visibility=host.Config.Notice==""?W.Visibility.Collapsed:W.Visibility.Visible;
        ContextText.Text=host.Config.Notice!=""?host.Config.Notice:current==null?$"{on} 项运行中  ·  共 {items.Count} 个":"关闭面板后仍在后台运行";
        InfoIcon.Visibility=current==null?W.Visibility.Collapsed:W.Visibility.Visible;
        if(current is not {} s)return;
        bool bad=s.NeedsRetry||s.Failure!="",wait=Waiting(s),ok=s.Enabled&&!bad&&!wait;
        Power.Tag=s.Enabled?"on":"off";Power.Content=s.Enabled?"已开启":"已关闭";Power.IsEnabled=!locked&&!s.Busy;
        AutomationProperties.SetName(Power,(s.Enabled?"关闭":"开启")+s.Info.Name);
        string status=bad||wait?s.Summary:!s.Enabled?"模块已关闭":s.Info.Id switch{
            "capture"=>"F1 已就绪，按下即可冻结画面","taskbar"=>"已应用到当前任务栏",_=>s.Summary};
        Result.Text=status;Result.ToolTip=s.Summary;
        Result.Foreground=ModuleArt.Paint(bad?"#FFAE83":ok?"#90EAD6":"#B4C3D8");
        ResultIcon.Data=M.Geometry.Parse(bad?"M7 1L14 13H0Z M7 5V9 M7 10V11":ok?"M1 7L5 11 13 3":"M1 7H13");
        ResultIcon.Stroke=Result.Foreground;
        if(backgroundValue!=null)backgroundValue.Text=bad?"待核对":ok?"已隐藏":wait?"正在核对":"系统默认";
        if(restartValue!=null)restartValue.Text=s.Enabled?"自动重新应用":"保持关闭";
        var cmd=s.Run?.Commands.FirstOrDefault();
        ActionButton.Visibility=cmd==null?W.Visibility.Collapsed:W.Visibility.Visible;CommandLabel.Text=cmd?.Name??"";
        AutomationProperties.SetName(ActionButton,CommandLabel.Text);
        RetryButton.Visibility=s.NeedsRetry?W.Visibility.Visible:W.Visibility.Collapsed;
    }
    public void Reveal(){
        if(!IsVisible){ShowHome();Show();}
        if(WindowState!=W.WindowState.Normal)WindowState=W.WindowState.Normal;
        Activate();
    }
    public void Finish(){finished=true;Close();}
    void Toggle(object sender,W.RoutedEventArgs e){if(current is {} s)host.Run(()=>host.Modules.Switch(s));}
    void ToggleLogin(object sender,W.RoutedEventArgs e)=>host.ToggleLogin();
    void Retry(object sender,W.RoutedEventArgs e){if(current is {} s)host.Run(()=>host.Modules.Retry(s));}
    void Execute(object sender,W.RoutedEventArgs e)=>current?.Run?.Commands.FirstOrDefault()?.Execute();
    void Drag(object sender,I.MouseButtonEventArgs e){if(e.LeftButton==I.MouseButtonState.Pressed)DragMove();}
    void Home(object sender,W.RoutedEventArgs e)=>ShowHome();
    void Collect(object sender,W.RoutedEventArgs e)=>Hide();
    void Log(object sender,W.RoutedEventArgs e)=>host.OpenLog();
    void Folder(object sender,W.RoutedEventArgs e)=>host.OpenConfig();
    void ExitKit(object sender,W.RoutedEventArgs e)=>host.ExitHost();
}
