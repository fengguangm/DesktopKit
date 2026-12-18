using M=System.Windows.Media;
using Point=System.Windows.Point;
using Rect=System.Windows.Rect;
namespace DesktopKit;

// Coordinates are in the 200 x 150 view box of the supplied DesktopKit design.
internal static class ModuleArt
{
    internal static readonly string[] Accents=["#5CE1F5","#A893FF","#FFB45E"];
    internal static M.Color C(string hex)=>(M.Color)M.ColorConverter.ConvertFromString(hex)!;
    internal static M.Color Tint(string hex,double alpha){
        var c=C(hex); c.A=(byte)Math.Round(255*alpha);return c;
    }
    internal static M.SolidColorBrush Paint(string hex,double opacity=1)=>new(Tint(hex,opacity));
    static M.Pen Pen(string hex,double w,double opacity=1)=>new(Paint(hex,opacity),w){
        StartLineCap=M.PenLineCap.Round,EndLineCap=M.PenLineCap.Round,LineJoin=M.PenLineJoin.Round};
    static M.LinearGradientBrush Gradient(string a,string b,bool diagonal=false)=>new(C(a),C(b),new Point(),new Point(diagonal?1:0,1));
    static M.RadialGradientBrush Glow(string color,double opacity)=>new(Tint(color,opacity),Tint(color,0));
    internal static M.Brush Band(string color,bool hover=false)=>new M.LinearGradientBrush(
        Tint(color,hover?.28:.20),Tint(color,hover?.11:.08),90);
    internal static M.Brush Back(int i)=>new M.LinearGradientBrush(new M.GradientStopCollection{
        new(C(i switch{0=>"#24435C",1=>"#30385F",_=>"#3E404C"}),0),new(C("#21314F"),.46),new(C("#1B2942"),1)},90);
    internal static M.DrawingImage Make(int index,M.RotateTransform? rotor=null){
        var group=new M.DrawingGroup();
        using(var p=group.Open()){
            p.DrawRectangle(M.Brushes.Transparent,null,new Rect(0,0,200,150));
            p.PushClip(new M.RectangleGeometry(new Rect(0,0,200,150)));
            string accent=Accents[index];
            void P(string path,M.Brush? fill,M.Pen? pen=null)=>p.DrawGeometry(fill,pen,M.Geometry.Parse(path));
            void O(double x,double y,double rx,double ry,M.Brush? fill,M.Pen? pen=null)=>p.DrawEllipse(fill,pen,new Point(x,y),rx,ry);
            void Ball(double x,double y,double r,M.Brush? fill,M.Pen? pen=null)=>O(x,y,r,r,fill,pen);
            var platform=index switch{
                0=>new[]{"#1E4D63","#12273A","#0C1828"},
                1=>new[]{"#3A2F6E","#1D1B3C","#121427"},
                _=>new[]{"#5A3A22","#2A2020","#16161F"}};
            O(100,132,70,13,Gradient("#0E1828","#05090F"));
            O(100,127,70,13,new M.RadialGradientBrush(new M.GradientStopCollection{
                new(C(platform[0]),0),new(C(platform[1]),.7),new(C(platform[2]),1)}){
                Center=new Point(.5,.4),GradientOrigin=new Point(.5,.4),RadiusX=.6,RadiusY=.6},Pen(accent,1,.45));
            var dash=Pen(accent,1,.25);dash.DashStyle=new M.DashStyle([2,4],0);
            O(100,127,54,8.5,null,dash);
            O(100,126,56,10,Glow("#000000",.6));
            O(100,123,55,13,Glow(accent,.42));
            if(index==0){
                p.PushTransform(new M.RotateTransform(-6,100,62));
                for(int n=8;n>=1;n--)p.DrawRoundedRectangle(Paint("#000000",.055),null,new Rect(53-n,34-n,93+n*2,67+n*2),9+n,9+n);
                p.DrawRoundedRectangle(Paint("#071A2A",.9),null,new Rect(56,31,92,66),8,8);
                var glass=Gradient("#BF2C8FB5","#0B2340",true);glass.GradientStops.Add(new(C("#EB12395C"),.55));
                p.DrawRoundedRectangle(glass,Pen("#7FEAFF",1,.7),new Rect(51,26,92,66),8,8);
                const string hills="M56 84 L78 62 L92 72 L116 46 L138 70";
                P(hills+" L138 87 L56 87Z",Gradient("#D95BE3F5","#400E6E9A"));
                P(hills,null,Pen("#B4FAFF",1.3));
                Ball(76,44,6,Paint("#A6F2FF",.85));
                P("M51 34 Q51 26 59 26 L110 26 L66 92 L59 92 Q51 92 51 84 Z",Gradient("#47FFFFFF","#00FFFFFF",true));
                p.Pop();
                const string corners="M40 34 V22 Q40 14 48 14 H60 M160 34 V22 Q160 14 152 14 H140 M40 92 V104 Q40 112 48 112 H60 M160 92 V104 Q160 112 152 112 H140";
                foreach(int n in new[]{11,9,7,5,4})P(corners,null,Pen(accent,n,n>=8?.065:.20));
                P(corners,null,Pen("#B8FBFF",2.6));
                var scan=Gradient("#005CE1F5","#005CE1F5");scan.EndPoint=new Point(1,0);
                scan.GradientStops.Add(new(C("#EF7FF4FF"),.5));p.DrawRectangle(scan,null,new Rect(28,61.2,144,1.6));
                Ball(150,62,12,Glow("#7FF4FF",.48));Ball(150,62,1.8,Paint("#E6FFFF"));
                const string cursor="M122 70 L127 104 L134 96 L142 110 L149 106 L141 92 L152 89 Z";
                p.PushTransform(new M.TranslateTransform(0,5));P(cursor,Paint("#000000",.45),Pen("#000000",6,.14));p.Pop();
                P(cursor,Gradient("#FFFFFF","#8EE9FA",true),Pen("#0E2E46",1.6));
            }else if(index==1){
                var guides=Pen("#CFC2FF",1,.55);guides.DashStyle=dash.DashStyle;
                P("M48 30V108 M152 30V108",null,guides);
                Ball(48,30,2,Paint("#EDE6FF"));Ball(152,30,2,Paint("#EDE6FF"));
                const string surface="M100 30 L150 56 L100 82 L50 56Z";
                for(int z=2;z>=0;z--){
                    p.PushTransform(new M.TranslateTransform(0,z*20));
                    p.PushTransform(new M.TranslateTransform(0,10));
                    for(int k=14;k>0;k-=2)P(surface,Paint("#000000",.045),Pen("#000000",k,.052));
                    p.Pop();
                    P("M50 56 L100 82 L150 56 L150 63 L100 89 L50 63 Z",z==0?Gradient("#E68C78F0","#CC3B2D99"):Gradient("#3A2C96","#1A1446"));
                    var top=z==0?Gradient("#E6E6DEFF","#8C5B48C8",true):Gradient("#BF5B49C9","#D92C2370",true);
                    if(z==0)top.GradientStops.Add(new(C("#8CA592FF"),.45));
                    P(surface,top,z==0?Pen("#F1ECFF",1.2):Pen(z==1?"#AD9CFF":"#9A86FF",1,.84));
                    p.Pop();
                }
                P("M100 30 L150 56 L139 61.7 L89 35.7 Z",Paint("#FFFFFF",.18));
                P("M100 42 L110 47 L100 52 L90 47 Z M113 49 L123 54 L113 59 L103 54 Z M87 49 L97 54 L87 59 L77 54 Z M100 56 L110 61 L100 66 L90 61 Z",Paint("#FBF8FF",.95));
                Ball(100,94,21,Glow("#D9CFFF",.35));
            }else{
                Ball(100,62,62,Glow("#FF9A3D",.45));
                for(int n=62;n>=53;n--)Ball(100,68,n,Paint("#000000",.07));
                var bezel=Gradient("#FFD9A3","#4A2A16");bezel.GradientStops.Add(new(C("#C77A34"),.35));
                Ball(100,62,53,bezel);
                Ball(100,62,49,new M.RadialGradientBrush(C("#2A2330"),C("#0B0D15")),Pen("#000000",2,.5));
                Ball(100,62,45,null,Pen(accent,1,.22));
                var blade=Gradient("#FFE0A6","#9C4A1E",true);blade.GradientStops.Add(new(C("#F59A45"),.5));
                if(rotor!=null)p.PushTransform(rotor);
                for(int i=0;i<7;i++){
                    p.PushTransform(new M.RotateTransform(i*360d/7,100,62));
                    P("M104 52 C118 47 128 32 121 20 C113 16 102 17 94 21 C103 29 104 41 97 51 Z",blade,Pen("#FFDDA6",.8,.8));
                    p.Pop();
                }
                if(rotor!=null)p.Pop();
                Ball(100,68,20,Glow("#000000",.66));
                var hub=new M.RadialGradientBrush(C("#FFE6B8"),C("#2A1C18")){GradientOrigin=new Point(.4,.35),Center=new Point(.4,.35),RadiusX=.7,RadiusY=.7};
                hub.GradientStops.Add(new(C("#B86E33"),.35));
                Ball(100,62,14,hub,Pen("#FFC77F",1.2));
                Ball(100,62,5,Paint("#1C1418"),Pen(accent,1,.7));Ball(96,57,3,Paint("#FFFFFF",.45));
                P("M62 30 A53 53 0 0 1 138 30",null,Pen("#FFFFFF",1.2,.35));
            }
            p.Pop();
        }
        var image=new M.DrawingImage(group);if(rotor==null)image.Freeze();
        return image;
    }
}
