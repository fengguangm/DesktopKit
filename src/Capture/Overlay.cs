using System.Drawing.Drawing2D;

namespace DesktopKit.Capture;

internal sealed class Overlay : Form
{
    readonly CaptureSession session;
    readonly Bitmap frame;
    readonly Selection select;
    readonly SolidBrush shade=new(Color.FromArgb(103,7,16,32));
    readonly SolidBrush panel=new(Color.FromArgb(246,20,31,50));
    readonly Pen outline=new(Color.FromArgb(64,238,186));
    readonly Pen shadow=new(Color.FromArgb(165,0,31,46));
    Font? hint;
    bool primary,registered;
    public Rectangle MonitorArea {get;}
    int Px(int px)=>Math.Max(1,(int)Math.Round(px*DeviceDpi/96.0));
    protected override bool ShowWithoutActivation => !primary;

    public Overlay(CaptureSession session,Rectangle bounds,Bitmap frame)
    {
        this.session=session;this.frame=frame;select=session.Selection;MonitorArea=bounds;
        Text="桌面工具箱 · 框选截图";
        FormBorderStyle=FormBorderStyle.None;ControlBox=false;StartPosition=FormStartPosition.Manual;
        AutoScaleMode=AutoScaleMode.None;ShowInTaskbar=false;TopMost=true;KeyPreview=true;
        SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.Opaque|ControlStyles.OptimizedDoubleBuffer,true);
        Bounds=bounds;Cursor=Cursors.Cross;
    }
    public void Present(bool active)
    {
        primary=active;
        var b=MonitorArea;
        _=Handle;
        Native.SetWindowPos(Handle,-1,b.Left,b.Top,b.Width,b.Height,0x10);
        Show();
        if(Bounds!=b)Native.SetWindowPos(Handle,-1,b.Left,b.Top,b.Width,b.Height,0x10);
        if(active){
            registered=Native.WTSRegisterSessionNotification(Handle,0);
            Native.SetForegroundWindow(Handle);Activate();Focus();
        }
        Update();
    }
    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        if(IsHandleCreated&&!Disposing&&!IsDisposed)BeginInvoke(session.CheckFocus);
    }
    protected override void WndProc(ref Message m)
    {
        // Display reconfiguration, lock, disconnect and suspend cancel the whole session.
        if((m.Msg==0x007e || (m.Msg==0x02b1 && (m.WParam==7||m.WParam==2||m.WParam==4)) ||
              (m.Msg==0x0218&&m.WParam==4))&&IsHandleCreated&&!Disposing){
            BeginInvoke(()=>session.Cancel(false));
        }
        base.WndProc(ref m);
    }
    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if(e.CloseReason==CloseReason.UserClosing&&!Disposing){
            e.Cancel=true;BeginInvoke(()=>session.Cancel());
        }
        base.OnFormClosing(e);
    }
    protected override bool ProcessCmdKey(ref Message msg,Keys keyData)
    {
        if(keyData==Keys.Escape){session.Cancel();return true;}
        if(keyData==(Keys.Control|Keys.C)){session.Output(false,this);return true;}
        if(keyData==(Keys.Control|Keys.S)){session.Output(true,this);return true;}
        if(keyData==Keys.Enter||keyData==Keys.F1)return true;
        return base.ProcessCmdKey(ref msg,keyData);
    }
    Point Absolute(Point p)=>new(p.X+MonitorArea.Left,p.Y+MonitorArea.Top);
    static Cursor Pointer(Grip g)=>g switch{
        Grip.Move=>Cursors.SizeAll,
        Grip.Left or Grip.Right=>Cursors.SizeWE,
        Grip.Top or Grip.Bottom=>Cursors.SizeNS,
        (Grip.Left|Grip.Top) or (Grip.Right|Grip.Bottom)=>Cursors.SizeNWSE,
        (Grip.Left|Grip.Bottom) or (Grip.Right|Grip.Top)=>Cursors.SizeNESW,
        _=>Cursors.Cross
    };
    protected override void OnMouseDown(MouseEventArgs e)
    {
        if(e.Button!=MouseButtons.Left||!session.CanDrag)return;
        session.ClearNotice();
        var p=Absolute(e.Location);Activate();Focus();Capture=true;
        Cursor=Pointer(select.Begin(p,Px(6)));session.Redraw(p);
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        if(!session.CanDrag)return;
        Point p=Absolute(e.Location);
        if(select.Dragging&&Capture){select.Update(p);session.Redraw(p);}
        else{Cursor=Pointer(select.Hit(p,Px(6)));session.PointAt(p);}
    }
    protected override void OnMouseUp(MouseEventArgs e)
    {
        if(!session.CanDrag||e.Button!=MouseButtons.Left||!select.Dragging)return;
        var p=Absolute(e.Location);
        select.End(p);Capture=false;Cursor=Pointer(select.Hit(p,Px(6)));session.Redraw(p);
    }
    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if(!Capture&&select.Dragging&&!Disposing&&session.CanDrag){
            select.DropCapture();session.Redraw();
        }
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g=e.Graphics;
        var box=select.Area;box.Offset(-MonitorArea.X,-MonitorArea.Y);
        int ox=select.Desktop.X-MonitorArea.X,oy=select.Desktop.Y-MonitorArea.Y;
        g.DrawImageUnscaled(frame,ox,oy);
        var previous=g.Save();
        if(select.HasArea)g.ExcludeClip(box);
        g.FillRectangle(shade,ClientRectangle);
        g.Restore(previous);
        if(select.HasArea){
            var border=box;
            border.Inflate(1,1);
            shadow.Width=Px(3);outline.Width=Px(1);
            g.DrawRectangle(shadow,border);g.DrawRectangle(outline,border);
            if(!select.Dragging){
                int r=Px(3);
                int[] x={box.Left,box.Left+box.Width/2,box.Right};
                int[] y={box.Top,box.Top+box.Height/2,box.Bottom};
                for(int i=0;i<3;i++)for(int j=0;j<3;j++){
                    if(i==1&&j==1||i==1&&box.Width<r*7||j==1&&box.Height<r*7)continue;
                    Rectangle h=new(x[i]-r,y[j]-r,r*2+1,r*2+1);
                    g.FillRectangle(Brushes.White,h);g.DrawRectangle(outline,h);
                }
            }
        }
        if(session.HintScreen!=this)return;
        hint??=new Font("Microsoft YaHei UI",Px(14),FontStyle.Regular,GraphicsUnit.Pixel);
        g.SmoothingMode=SmoothingMode.AntiAlias;
        if(!select.Dragging){
            string text=session.Notice ?? (select.HasArea?"Ctrl+C  复制     Ctrl+S  另存 PNG     Esc  取消":"拖动鼠标框选截图区域     Esc  取消");
            int w=Math.Min(Width-Px(16),TextRenderer.MeasureText(text,hint).Width+Px(38)),h=Px(40);
            int x=(Width-w)/2, y=Height-h-Px(36);
            if(select.HasArea){
                x=Math.Clamp(box.Right-w,Px(8),Math.Max(Px(8),Width-w-Px(8)));
                if(box.Bottom+h+Px(19)<=Height)y=Math.Max(Px(8),box.Bottom+Px(11));
                else if(box.Top>h+Px(19))y=box.Top-h-Px(11);
                else y=Height-h-Px(15);
            }
            var strip=new Rectangle(x,y,w,h);
            g.FillRoundedRectangle(panel,strip,new SizeF(Px(10),Px(10)));
            var color=session.Notice==null?Color.White:Color.FromArgb(255,211,121);
            TextRenderer.DrawText(g,text,hint,strip,color,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis);
        }
    }
    protected override void Dispose(bool disposing)
    {
        if(disposing){
            if(registered&&IsHandleCreated){Native.WTSUnRegisterSessionNotification(Handle);registered=false;}
            hint?.Dispose();panel.Dispose();shade.Dispose();shadow.Dispose();outline.Dispose();
        }
        base.Dispose(disposing);
    }
}
