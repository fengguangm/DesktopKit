namespace DesktopKit.Capture;

[Flags]
internal enum Grip { New=0, Left=1, Top=2, Right=4, Bottom=8, Move=16 }

// All coordinates are physical pixels in the virtual desktop. Rectangles are half-open.
internal sealed class Selection(Rectangle desktop)
{
    public Rectangle Desktop { get; }=desktop;
    public Rectangle Area { get; private set; }
    public bool HasArea=>Area.Width>0&&Area.Height>0;
    public bool Dragging {get;private set;}
    public Rectangle Source=>new(Area.Left-Desktop.Left,Area.Top-Desktop.Top,Area.Width,Area.Height);
    Rectangle start;
    Point anchor;
    Grip grip;
    public Grip Hit(Point p,int radius)
    {
        if(!HasArea)return Grip.New;
        var r=Area;
        if(p.X<r.Left-radius||p.X>r.Right+radius||p.Y<r.Top-radius||p.Y>r.Bottom+radius)return Grip.New;
        Grip edges=0;
        if(Math.Min(Math.Abs(p.X-r.Left),Math.Abs(p.X-r.Right))<=radius)
            edges|=Math.Abs(p.X-r.Left)<=Math.Abs(p.X-r.Right)?Grip.Left:Grip.Right;
        if(Math.Min(Math.Abs(p.Y-r.Top),Math.Abs(p.Y-r.Bottom))<=radius)
            edges|=Math.Abs(p.Y-r.Top)<=Math.Abs(p.Y-r.Bottom)?Grip.Top:Grip.Bottom;
        return edges!=0 ? edges : r.Contains(p)?Grip.Move:Grip.New;
    }
    Point Limit(Point p) => new(Math.Clamp(p.X,Desktop.Left,Desktop.Right),Math.Clamp(p.Y,Desktop.Top,Desktop.Bottom));
    Point Edge(Point p) => new(p.X==Desktop.Right-1?Desktop.Right:p.X,p.Y==Desktop.Bottom-1?Desktop.Bottom:p.Y);
    static Rectangle Span(int x1,int y1,int x2,int y2)=>Rectangle.FromLTRB(
        Math.Min(x1,x2),Math.Min(y1,y2),Math.Max(x1,x2),Math.Max(y1,y2));
    public Grip Begin(Point p,int radius)
    {
        anchor=Limit(p);start=Area;grip=Hit(anchor,radius);Dragging=true;
        if(grip==Grip.New)Area=Rectangle.Empty;
        return grip;
    }
    public void Update(Point p)
    {
        if(!Dragging)return;
        p=Limit(p);
        if(grip==Grip.Move){
            Area=new(Math.Clamp(start.Left+p.X-anchor.X,Desktop.Left,Desktop.Right-start.Width),
                     Math.Clamp(start.Top+p.Y-anchor.Y,Desktop.Top,Desktop.Bottom-start.Height),start.Width,start.Height);
        }else if(grip==Grip.New){
            var a=Edge(anchor);var b=Edge(p);
            Area=Span(a.X,a.Y,b.X,b.Y);
        }else{
            var q=Edge(p);var a=Edge(anchor);
            int dx=q.X-a.X,dy=q.Y-a.Y;
            int l=start.Left,t=start.Top,r=start.Right,b=start.Bottom;
            if((grip&Grip.Left)!=0)l=Math.Clamp(l+dx,Desktop.Left,Desktop.Right);
            if((grip&Grip.Top)!=0)t=Math.Clamp(t+dy,Desktop.Top,Desktop.Bottom);
            if((grip&Grip.Right)!=0)r=Math.Clamp(r+dx,Desktop.Left,Desktop.Right);
            if((grip&Grip.Bottom)!=0)b=Math.Clamp(b+dy,Desktop.Top,Desktop.Bottom);
            Area=Span(l,t,r,b);
        }
    }
    public void End(Point p)
    {
        Update(p);Dragging=false;
        if(!HasArea)Area=Rectangle.Empty;
    }
    public void DropCapture(){Dragging=false;if(!HasArea)Area=Rectangle.Empty;}
}
