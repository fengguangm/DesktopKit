using System.Drawing.Drawing2D;
using System.Diagnostics;

namespace DesktopKit.Fans;

internal sealed class FanWindow:Form
{
    static Color Hex(int rgb)=>Color.FromArgb(255,(rgb>>16)&255,(rgb>>8)&255,rgb&255);
    static readonly Color Blue=Hex(0x5CE1F5), Ink=Hex(0xF2F7FF),Muted=Hex(0xB4C3D8),
        Bg=Hex(0x111C2F), Light=Hex(0x354965), Green=Hex(0x45E0B2), Rust=Hex(0xFFB45E), Surface=Hex(0x22314B),
        Watch=Hex(0x78B6FF),Sub=Hex(0x8FA5C3),Dark=Hex(0x101B2D);
    readonly Owner? owner;
    readonly Store store;
    readonly float scale;
    readonly ControlLoop loop;
    readonly SurfacePanel canvas;
    readonly Bevel save,apply,reset,include,nextPage;
    readonly Picker header;
    readonly NumberWell[] fields=new NumberWell[10];
    FanGroup[] groups=[];
    int page;
    FanGroup? Selected=>header.SelectedIndex>=0&&header.SelectedIndex<groups.Length?groups[header.SelectedIndex]:null;
    string EditKey=>Selected?.Key??"shared";
    Profile Current=>settings.For(EditKey);
    double? Source(Reading? r)=>r==null?null:Selected?.Role==FanRole.Cpu?r.Cpu:r.Temperature;
    readonly NumericUpDown[] temp=new NumericUpDown[5],speed=new NumericUpDown[5];
    readonly System.Windows.Forms.Timer signal=new(){Interval=300};
    readonly System.Windows.Forms.Timer localF1=new(){Interval=32};
    bool f1Held;
    ResumeCheck? startup;
    int attempts;
    string resumeError="";
    bool Managed=>owner?.Managed==true;
    [System.Runtime.InteropServices.DllImport("user32.dll")]static extern short GetAsyncKeyState(int key);
    static bool F1Down()=>GetAsyncKeyState((int)Keys.F1)<0;
    readonly ToolTip help=new();
    Presets settings;
    View view=new(null,new(),false,"");
    string listKey="initial",feedback="",message="",status="",hint="",forecast="";
    Color messageColor=Muted;
    bool changing,closing,done,applying,dirty;
    long feedbackUntil;
    bool Active=>view.Targets.Count!=0;
    int S(int n)=>(int)Math.Round(n*scale);
    Rectangle Rect(int x,int y,int w,int h)=>new(S(x),S(y),S(w),S(h));
    const string Chinese="Microsoft YaHei UI";
    static readonly string Digits=FontFamily.Families.Any(f=>f.Name=="Bahnschrift")?"Bahnschrift":"Segoe UI";
    static Font Face(float n,bool bold=false,bool number=false)=>new(number?Digits:Chinese,n,bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel);
    static GraphicsPath Round(float x,float y,float w,float h,float r){
        var path=new GraphicsPath();float d=r*2;
        path.AddArc(x,y,d,d,180,90);path.AddArc(x+w-d,y,d,d,270,90);
        path.AddArc(x+w-d,y+h-d,d,d,0,90);path.AddArc(x,y+h-d,d,d,90,90);
        path.CloseFigure();return path;
    }
    static void PanelFace(Graphics g,int x,int y,int w,int h,int radius,Color top,Color bottom,Color rim,bool inset=false,bool shadow=false){
        if(shadow){
            for(int n=4;n>=1;n--){
                using var layer=Round(x-n,y+4-n,w+n*2,h+n*2,radius+n);
                using var shade=new SolidBrush(Color.FromArgb(18+(4-n)*7,Color.Black));g.FillPath(shade,layer);
            }
        }
        using var path=Round(x+.5f,y+.5f,w-1,h-1,radius);
        using var brush=new LinearGradientBrush(new Rectangle(x,y,w,h),top,bottom,90f);
        g.FillPath(brush,path);
        var old=g.Save();g.SetClip(path,CombineMode.Intersect);
        using(var highlight=new Pen(inset?Color.FromArgb(70,Color.Black):Color.FromArgb(21,Color.White),1)){
            g.DrawLine(highlight,x,y+1,w+x,y+1);
        }
        if(inset){
            using var shade=new LinearGradientBrush(new Rectangle(x,y,w,10),Color.FromArgb(88,Color.Black),Color.Transparent,90f);
            g.FillRectangle(shade,x,y,w,10);
        }
        g.Restore(old);
        using var edge=new Pen(rim);g.DrawPath(edge,path);
    }
    static void Line(Graphics g,Color ink,float x,float y,float endX,float endY,float thickness=1){
        using var p=new Pen(ink,thickness){StartCap=LineCap.Round,EndCap=LineCap.Round};g.DrawLine(p,x,y,endX,endY);
    }
    static void TextBox(Graphics g,string text,int x,int y,int w,int h,float size,Color color,
        bool bold=false,bool digits=false,StringAlignment align=StringAlignment.Near,bool wrap=false){
        using var f=Face(size,bold,digits);using var brush=new SolidBrush(color);
        using var fmt=new StringFormat{LineAlignment=StringAlignment.Center,Alignment=align,Trimming=StringTrimming.EllipsisCharacter,
            FormatFlags=wrap?0:StringFormatFlags.NoWrap};
        g.DrawString(text,f,brush,new RectangleF(x,y,w,h),fmt);
    }
    static void LockIcon(Graphics g,float x,float y,Color c){
        using var pen=new Pen(c,1.15f);using var box=Round(x,y+4,8,6,1.5f);
        g.DrawPath(pen,box);g.DrawArc(pen,x+1.5f,y,5,8,180,180);
    }
    static void Bar(Graphics g,int x,int y,int h,Color c){
        for(int i=9;i>=3;i-=2){
            using var b=new SolidBrush(i==3?c:Color.FromArgb(22,c));
            using var p=Round(x+(3-i)/2f,y,i,h,1.4f);g.FillPath(b,p);
        }
    }
    static void Badge(Graphics g,string label,int x,int y,int w,Color color,bool dash=false,string mark=""){
        using var path=Round(x+.5f,y+.5f,w-1,20,10);
        using var p=new Pen(Color.FromArgb(dash?180:90,color)){DashStyle=dash?DashStyle.Dash:DashStyle.Solid};
        using var fill=new SolidBrush(Color.FromArgb(dash?7:24,color));
        g.FillPath(fill,path);g.DrawPath(p,path);
        if(mark=="eye"){
            using var pen=new Pen(color,1.1f);g.DrawEllipse(pen,x+9,y+7,10,7);
            using var dot=new SolidBrush(color);g.FillEllipse(dot,x+12,y+9,4,3.5f);
        }else if(mark=="dot"){
            using var b=new SolidBrush(color);using var glow=new SolidBrush(Color.FromArgb(42,color));
            g.FillEllipse(glow,x+4,y+4,13,13);g.FillEllipse(b,x+7,y+7,7,7);
        }
        int left=mark==""?0:15;
        TextBox(g,label,x+left,y,w-left,20,11.6f,Color.FromArgb(255,(color.R+238)/2,(color.G+245)/2,(color.B+255)/2),false,false,StringAlignment.Center);
    }
    sealed class SurfacePanel(FanWindow form):Panel{
        protected override void OnPaintBackground(PaintEventArgs e){}
        protected override void OnPaint(PaintEventArgs e){
            var g=e.Graphics;g.ScaleTransform(form.scale,form.scale);g.SmoothingMode=SmoothingMode.AntiAlias;
            g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;form.DrawSurface(g);
        }
        public void Init(){DoubleBuffered=true;ResizeRedraw=true;}
    }
    sealed class Bevel(float scale):Button{
        bool over,pressed;
        protected override void OnPaintBackground(PaintEventArgs e){}
        protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);over=true;Invalidate();}
        protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);over=pressed=false;Invalidate();}
        protected override void OnMouseDown(MouseEventArgs e){base.OnMouseDown(e);pressed=true;Invalidate();}
        protected override void OnMouseUp(MouseEventArgs e){pressed=false;base.OnMouseUp(e);Invalidate();}
        protected override void OnPaint(PaintEventArgs e){
            var g=e.Graphics;
            Color back=Name switch{"apply"=>Hex(0x20304B),"include"=>Hex(0x3A4458),"pages"=>Hex(0x121D31),_=>Hex(0x1C2B45)};
            using(var backdrop=new SolidBrush(back))g.FillRectangle(backdrop,ClientRectangle);
            g.SmoothingMode=SmoothingMode.AntiAlias;g.ScaleTransform(scale,scale);
            int width=(int)Math.Round(Width/scale),height=(int)Math.Round(Height/scale)-2;
            bool primary=Enabled&&Name=="apply",restore=primary&&Text!="确认并启用";
            Color a=primary?(restore?Hex(0x7BF2CF):Hex(0x7DEEFB)):Hex(0x30466A);
            Color b=primary?(restore?Hex(0x35C99C):Hex(0x3CC4DE)):Hex(0x23344F);
            if(Name=="include"&&Text.StartsWith("✓")){a=Hex(0x22665F);b=Hex(0x194C4B);}
            if(!Enabled&&Name!="include")a=b=Hex(0x2A3C57);
            if(pressed)g.TranslateTransform(0,1);
            using var face=Round(.5f,.5f,width-1,height,9);
            using var skin=new LinearGradientBrush(new Rectangle(0,0,width,height+2),a,b,90f);
            g.FillPath(skin,face);
            if(over&&Enabled){
                using var tint=new SolidBrush(Color.FromArgb(23,Color.White));g.FillPath(tint,face);
            }
            // Shape smoothing doesn't affect DrawString. Hint the glyphs separately on this opaque face.
            g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            var ink=Enabled||Name=="include"?(primary?Hex(0x083038):Ink):Hex(0xACBDD3);
            bool locked=Name=="apply"&&!Enabled;
            float mid=height*.5f+.5f;
            if(locked)LockIcon(g,24,mid-5,ink);
            if(Name=="reset"){
                using var pen=new Pen(ink,1.45f){StartCap=LineCap.Round,EndCap=LineCap.Round};
                g.DrawArc(pen,16,mid-5.5f,11,11,12,292);
                Line(g,ink,24.8f,mid-7.5f,25.6f,mid-3.7f,1.45f);
                Line(g,ink,25.6f,mid-3.7f,21.8f,mid-3,1.45f);
            }
            int offset=locked||Name=="reset"?20:0;
            TextBox(g,Text,offset,1,width-offset,height,Name=="apply"?15:Name is "pages" or "include"?13:14,ink,false,false,StringAlignment.Center);
            if(Focused&&ShowFocusCues){using var p=new Pen(Blue,2);using var ring=Round(2,2,width-4,height-4,7);g.DrawPath(p,ring);}
        }
    }
    sealed class Picker:ComboBox{
        [System.Runtime.InteropServices.DllImport("uxtheme.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode)]
        static extern int SetWindowTheme(nint h,string name,string? id);
        protected override void OnHandleCreated(EventArgs e){base.OnHandleCreated(e);SetWindowTheme(Handle,"DarkMode_CFD",null);}
        // Paint only the closed face; Windows still owns list navigation and selection.
        protected override void WndProc(ref Message m){
            const int WM_PAINT=15, WM_PRINT=0x317, WM_PRINTCLIENT=0x318;
            bool printing=m.Msg is WM_PRINT or WM_PRINTCLIENT && m.WParam!=0;
            if(!printing)base.WndProc(ref m);
            if((m.Msg!=WM_PAINT&&!printing)||!IsHandleCreated||Width<60||Height<12)return;
            using var g=printing?Graphics.FromHdc(m.WParam):Graphics.FromHwnd(Handle);
            var scale=DeviceDpi/96f;
            using(var face=new SolidBrush(BackColor))g.FillRectangle(face,ClientRectangle);
            TextRenderer.DrawText(g,Text,Font,new Rectangle((int)(4*scale),0,Width-(int)(32*scale),Height),
                Enabled?Ink:Muted,TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis);
            g.SmoothingMode=SmoothingMode.AntiAlias;
            float x=Width-14*scale,y=Height/2f;
            Color edge=Enabled?SelectedIndex==0?Green:Blue:Sub;
            Line(g,edge,x-4*scale,y-2*scale,x,y+2*scale,1.5f*scale);
            Line(g,edge,x+4*scale,y-2*scale,x,y+2*scale,1.5f*scale);
            if(Focused&&ShowFocusCues)Line(g,Blue,3,Height-1,Width-4,Height-1,scale);
        }
        protected override void OnDrawItem(DrawItemEventArgs e){
            if(e.Index<0||e.Index>=Items.Count)return;
            bool hot=e.State.HasFlag(DrawItemState.Selected)&&!e.State.HasFlag(DrawItemState.ComboBoxEdit);
            using var b=new SolidBrush(hot?Hex(0x314F78):BackColor);e.Graphics.FillRectangle(b,e.Bounds);
            TextRenderer.DrawText(e.Graphics,GetItemText(Items[e.Index]),Font,e.Bounds,Enabled?Ink:Muted,
                TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis);
        }
    }
    sealed class NumberWell:Panel{
        public bool Lit;
        public NumberWell(){DoubleBuffered=true;}
        protected override void OnPaint(PaintEventArgs e){
            var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
            PanelFace(g,0,0,Width,Height,7,Bg,Hex(0x16233A),ContainsFocus?Blue:Lit?Hex(0x317786):Hex(0x0C1526),true);
        }
    }
    NumericUpDown Number(int i,int y,string title,int field){
        int left=499+i*86;
        var well=new NumberWell{Bounds=Rect(left,y,78,30),BackColor=Hex(0x1D2C46)};
        fields[field]=well;canvas.Controls.Add(well);
        var n=new NumericUpDown{Font=Face(13*scale,true,true),TextAlign=HorizontalAlignment.Center,
            BackColor=Hex(0x142138),BorderStyle=BorderStyle.None,ForeColor=Ink,Minimum=0,Maximum=100,AccessibleName=title};
        n.Bounds=Rect(5,5,68,20);n.Top=(well.Height-n.Height)/2;
        n.Enter+=(_,_)=>well.Invalidate();n.Leave+=(_,_)=>well.Invalidate();
        n.ValueChanged+=(_,_)=>Edit();well.Controls.Add(n);
        foreach(Control child in n.Controls)if(child is not TextBoxBase){
            child.Paint+=(_,args)=>{
                var g=args.Graphics;g.Clear(n.BackColor);g.SmoothingMode=SmoothingMode.AntiAlias;
                if(!n.Enabled)return;
                float x=child.Width/2f,h=child.Height;
                var c=well.ContainsFocus?Blue:Muted;
                for(int j=0;j<=1;j++){
                    float y=h*(j==0?.32f:.68f),d=(j==0?1:-1)*2*scale;
                    Line(g,c,x-3*scale,y+d/2,x,y-d/2,1.2f);Line(g,c,x,y-d/2,x+3*scale,y+d/2,1.2f);
                }
            };
        }
        return n;
    }
    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(nint handle,int key,ref int value,int size);
    static readonly Color Caption=Hex(0x284361);
    protected override void OnHandleCreated(EventArgs e){
        base.OnHandleCreated(e);
        if(SystemInformation.HighContrast)return;
        void Style(int attribute,int value)=>DwmSetWindowAttribute(Handle,attribute,ref value,sizeof(int));
        Style(20,1); // Dark caption buttons
        Style(34,ColorTranslator.ToWin32(Hex(0x344D68)));
        Style(35,ColorTranslator.ToWin32(Caption));
        Style(36,ColorTranslator.ToWin32(Ink));
    }
    public FanWindow(Owner? owner,Store store){
        this.owner=owner;this.store=store;settings=store.Load();
        if(owner?.Resume==true){
            ShowInTaskbar=false;Opacity=0;
            var approval=CurveApproval.Load(FanSession.Approval);
            if(!store.Locked&&store.HasFile&&approval?.Matches(Environment.MachineName,settings)==true)startup=new ResumeCheck(approval);
            else resumeError="曲线或设备已变更，未自动调速。请重新确认。";
        }
        Text="桌面工具箱 · 风扇控制";Icon=Icon.ExtractAssociatedIcon(Environment.ProcessPath!);
        StartPosition=FormStartPosition.CenterScreen;FormBorderStyle=FormBorderStyle.FixedSingle;MaximizeBox=false;
        AutoScaleMode=AutoScaleMode.None;scale=DeviceDpi/96f;BackColor=Bg;DoubleBuffered=true;
        var work=Screen.FromPoint(Cursor.Position).WorkingArea;
        ClientSize=new(Math.Min(S(960),work.Width-22),Math.Min(S(620),work.Height-S(50)));
        AutoScroll=true;AutoScrollMinSize=new(S(960),S(620));
        canvas=new SurfacePanel(this){Bounds=Rect(0,0,960,620),BackColor=Bg};
        canvas.Init();canvas.AccessibleName="风扇状态与分组曲线";Controls.Add(canvas);
        header=new Picker{Bounds=Rect(721,94,198,28),Font=Face(13*scale),DropDownStyle=ComboBoxStyle.DropDownList,
            FlatStyle=FlatStyle.Flat,BackColor=Hex(0x243651),ForeColor=Ink,AccessibleName="选择要编辑的独立风扇或联动组",
            DrawMode=DrawMode.OwnerDrawFixed,ItemHeight=S(21),IntegralHeight=false,DropDownHeight=S(224)};
        header.Top=S(107)-header.Height/2;
        using(var clip=Round(0,0,header.Width,header.Height,S(6)))header.Region=new Region(clip);
        header.Items.Add("读取主板…");header.SelectedIndex=0;canvas.Controls.Add(header);
        header.SelectedIndexChanged+=(_,_)=>{if(!changing){feedbackUntil=0;LoadCurve();}};
        for(int i=0;i<5;i++){
            temp[i]=Number(i,351,$"第 {i+1} 点温度",i);speed[i]=Number(i,389,$"第 {i+1} 点转速",5+i);
            temp[i].Maximum=80;
        }
        temp[0].Enabled=false;speed[4].Enabled=false;
        Bevel ButtonAt(string id,string text,int x,int y,int w,int h,Action click){
            var b=new Bevel(scale){Name=id,Bounds=Rect(x,y,w,h+2),Text=text,BackColor=Hex(0x20304B),UseVisualStyleBackColor=false,
                FlatStyle=FlatStyle.Flat,Cursor=Cursors.Hand};
            using(var clip=Round(0,0,b.Width,b.Height,S(9)))b.Region=new Region(clip);
            b.FlatAppearance.BorderSize=0;b.Click+=(_,_)=>click();canvas.Controls.Add(b);return b;
        }
        reset=ButtonAt("reset","重置曲线",429,455,108,34,()=>{settings=settings.With(EditKey,Current with{Line=Curve.Default()});dirty=true;LoadCurve();});
        save=ButtonAt("save","保存预设",823,455,100,34,Save);
        apply=ButtonAt("apply","确认并启用",788,545,136,38,ApplyOrStop);
        include=ButtonAt("include","参与调速",593,92,111,30,()=>{
            settings=settings.With(EditKey,Current with{Included=!Current.Included});
            dirty=true;feedbackUntil=0;RefreshDisplay();
        });
        help.SetToolTip(include,"切换当前风扇或联动组是否参与调速。点击确认并启用后生效。");
        nextPage=ButtonAt("pages","下一页",265,289,94,26,()=>{page++;RefreshDisplay();});
        nextPage.Visible=false;
        apply.Enabled=false;
        help.SetToolTip(apply,Managed?"启用后下次启动会先核对设备，再恢复曲线。恢复主板控制会同时取消自动调速。":"仅本次启用。关闭窗口只收起，退出工具箱会尝试恢复主板控制。");
        loop=new ControlLoop(owner,v=>Post(()=>UpdateReading(v)),()=>Post(()=>{done=true;Close();}));
        signal.Tick+=(_,_)=>{
            if(!closing&&owner?.Reveal()==true){WindowState=FormWindowState.Normal;ShowInTaskbar=true;Opacity=1;Show();Activate();BringToFront();}
        };
        if(owner!=null){
            Activated+=(_,_)=>{f1Held=F1Down();localF1.Start();};
            Deactivate+=(_,_)=>localF1.Stop();
            localF1.Tick+=(_,_)=>{
                bool down=F1Down();
                if(!closing&&down&&!f1Held&&ContainsFocus&&ModifierKeys==Keys.None&&GetAsyncKeyState(0x5b)>=0&&GetAsyncKeyState(0x5c)>=0)
                    owner.RequestShot();
                f1Held=down;
            };
        }
        Shown+=(_,_)=>{if(owner?.Resume==true)Hide();signal.Start();loop.Start();};
        LoadCurve();
    }
    void Post(Action action){try{if(IsHandleCreated&&!IsDisposed)BeginInvoke(action);}catch(InvalidOperationException){}}
    void LoadCurve(){
        changing=true;
        for(int i=0;i<5;i++){
            temp[i].Value=Current.Line.Degrees[i];speed[i].Minimum=40;speed[i].Value=Current.Line.Percent[i];
        }
        changing=false;RefreshDisplay();
    }
    void Edit(){
        if(changing)return;
        settings=settings.With(EditKey,Current with{Line=new(temp.Select(n=>(int)n.Value).ToArray(),speed.Select(n=>(int)n.Value).ToArray())});
        dirty=true;feedbackUntil=0;RefreshDisplay();
    }
    static string Deg(double? v)=>v is double t?$"{t:0} °C":"—";
    static string Rpm(Channel? f)=>f?.Rpm is int rpm?$"{rpm:N0} RPM":"—";
    void UpdateReading(View value){
        if(closing)return;
        view=value;
        var next=FanGroup.Build(value.Data?.Fans??[]);
        string identity=string.Join('|',next.SelectMany(g=>g.Members.Select(m=>g.Key+":"+m.Id+":"+m.Name)));
        string oldKey=EditKey;
        groups=next;
        if(listKey!=identity){
            changing=true;listKey=identity;header.Items.Clear();
            foreach(var group in groups)header.Items.Add(group.Name);
            if(groups.Length==0)header.Items.Add("曲线预览");
            header.SelectedIndex=Math.Max(0,Array.FindIndex(groups,g=>g.Key==oldKey));
            changing=false;LoadCurve();
        }
        if(value.Pending||value.Targets.Count>0||value.Message!="")applying=false;
        if(startup!=null){
            attempts++;
            try{
                if(value.Data==null||value.Message!="")throw new InvalidOperationException("传感器未就绪。");
                var plan=startup.Inspect(value.Data);
                if(plan!=null){
                    startup=null;applying=true;loop.Apply(plan);
                }
            }catch(InvalidOperationException ex){
                startup?.Reset();
                if(attempts>=25||value.Data?.Conflict==true){
                    startup=null;resumeError="未自动调速。"+ex.Message;
                }
            }
        }
        owner?.Problem(value.Pending||resumeError!=""||(!Active&&value.Message!=""&&!value.Message.StartsWith("已请求恢复")));
        RefreshDisplay();
    }
    Plan Choice()=>Plan.From(view.Data!,settings);
    void RefreshDisplay(){
        var r=view.Data;
        var steps=Current.Line;var t=Source(r);var err=steps.Error();
        int pages=Math.Max(1,((r?.Fans.Count(f=>!f.Gpu)??0)+3)/4);
        page%=pages;
        nextPage.Visible=pages>1;
        nextPage.Text=$"下页  {page+1}/{pages}";
        include.Text=Current.Included?"✓ 参与调速":"主板自动";
        include.AccessibleName="此组"+include.Text+"，点击切换";
        bool busy=Active||applying||view.Pending||startup!=null;
        for(int i=0;i<5;i++){temp[i].Enabled=!busy&&i!=0;speed[i].Enabled=!busy&&i!=4;}
        reset.Enabled=!busy;save.Enabled=!busy&&!store.Locked&&settings.Error()==null;
        include.Enabled=!busy&&!store.Locked&&Selected!=null;
        save.Text=dirty?"保存预设 *":"保存预设";
        hint=err??(Selected?.Role==FanRole.Shared?"编号风扇共用目标百分比，实际转速可不同。":"每个已识别的接口可单独编辑曲线，右上角切换分组。");
        forecast=err!=null?"请检查曲线":t==null?"暂无温度":$"预览目标   {Deg(t)} → {steps.At(t.Value)}%";
        int segment=t.HasValue&&err==null?Math.Clamp(Array.FindLastIndex(steps.Degrees,x=>x<=t.Value),0,4):-1;
        foreach(var (field,index) in fields.Select((field,index)=>(field,index))){
            bool lit=index%5==segment;
            if(field.Lit!=lit){field.Lit=lit;field.Invalidate();}
        }
        header.Enabled=groups.Length>1;
        string? reason=settings.Error();
        if(r!=null&&reason==null){
            try{Regulator.Validate(r,Choice());}catch(InvalidOperationException ex){reason=ex.Message;}
        }
        status=view.Pending?"恢复重试":Active?"调速中":startup!=null?"核对设备":applying?"正在切换":"只读预览";
        apply.Text=Active?"恢复主板控制":view.Pending?"重试恢复":"确认并启用";
        apply.Enabled=Active||view.Pending||(r!=null&&owner!=null&&!store.Locked&&!busy&&reason==null);
        messageColor=Muted;
        if(view.Pending){message="尚未确认恢复成功，正在重试。请检查散热，必要时正常重启电脑。";messageColor=Rust;}
        else if(Active){
            message=$"正在调节 {view.Targets.Count} 路风扇。"+(Managed?"启动时核对分组并恢复。点“恢复主板控制”同时关闭自动调速。":"关闭窗口后继续运行。点“恢复主板控制”停止全部调速。");
            messageColor=Green;
            if(view.Message!=""){message=view.Message;messageColor=Rust;}
        }
        else if(startup!=null)message="正在核对主板、风扇与温度，确认读数稳定后自动调速。";
        else if(resumeError!=""){message=resumeError;messageColor=Rust;}
        else if(store.Locked){message="预设文件版本不兼容或已损坏，已保留原文件。";messageColor=Rust;}
        else if(Environment.TickCount64<feedbackUntil){message=feedback;messageColor=Blue;}
        else if(view.Message!=""){message=view.Message;messageColor=Rust;}
        else if(r==null)message="正在读取温度和转速…";
        else if(r.Conflict){message="检测到 Fan Control，可编辑预设，已阻止接管。";messageColor=Rust;}
        else if(r.Issue!="")message=r.Issue;
        else if(owner==null)message="独立预览。需要调速时，请从桌面工具箱打开风扇面板。";
        else if(groups.Length==0)message="未找到同时具备转速反馈与调速通道的主板风扇。";
        else message=reason??($"将调节 {Choice().Members.Length} 路风扇。"+(groups.Any(g=>g.Role==FanRole.Shared&&settings.For(g.Key).Included)?
            "仅有编号的风扇将一起调速。若接有水泵，请将该组切换为“主板自动”。":
            "选择右上角分组可单独设置曲线，点击“参与调速”可将该组交由主板。"));
        string speeds=r==null?"":string.Join("，",r.Fans.Select(f=>$"{f.Name} {Rpm(f)}" + (f.Duty.HasValue?$" {f.Duty}%":"")));
        canvas.AccessibleDescription=$"{status}，CPU 封装 {Deg(r?.Cpu)}，显卡核心温度 {Deg(r?.Gpu)}。{speeds}。{forecast}。{hint}。{message}";
        canvas.Invalidate();
    }
    void Flash(string message){feedback=message;feedbackUntil=Environment.TickCount64+4000;RefreshDisplay();}
    bool SaveNow(){
        try{store.Save(settings);dirty=false;Flash("预设已保存，风扇控制权未改变。");return true;}
        catch{Flash("保存失败，请检查预设格式和目录权限。");return false;}
    }
    void Save()=>SaveNow();
    void ApplyOrStop(){
        if(Active||view.Pending){loop.Release(true);return;}
        if(view.Data==null||owner==null||applying||startup!=null)return;
        var p=Choice();
        try{Regulator.Validate(view.Data,p);}catch(Exception ex){Flash(ex.Message);return;}
        var preview=p.Goals(view.Data,true);
        var selected=groups.Where(g=>settings.For(g.Key).Included).ToArray();
        string list=string.Join("\n",selected.Select(g=>$"{g.Name}    →    {preview[g.Members[0].Id]}%"+
            (g.Role==FanRole.Shared?"  ("+string.Join("、",g.Members.Select(f=>f.Name))+")":"")));
        string persistence=Managed?"下次启动将核对设备和分组后恢复。恢复主板控制会取消自动调速。":"仅本次启用，关闭面板后仍会运行。";
        string summary=$"共 {preview.Count} 路，显卡保持自动控制。\n\n{list}\n\n请确认以上接口接的是普通风扇，编号接口也可能接有水泵。若不确定，请选“否”。\n\n{persistence}";
        if(MessageBox.Show(this,summary,"确认调速范围",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
        if(view.Data==null||!p.SameHardware(Choice())){Flash("接口已改变，请重新确认。");return;}
        if(!SaveNow())return;
        feedbackUntil=0;resumeError="";applying=true;RefreshDisplay();loop.Apply(p);
    }
    protected override void OnFormClosing(FormClosingEventArgs e){
        if(!done){
            if(e.CloseReason==CloseReason.UserClosing&&!closing&&owner!=null&&!owner.Stopping&&(Active||applying||view.Pending||startup!=null)){
                e.Cancel=true;Hide();return;
            }
            if(e.CloseReason==CloseReason.UserClosing&&dirty&&!Active&&!closing&&owner?.Stopping!=true){
                var ask=MessageBox.Show(this,"保存修改过的预设？","风扇控制",MessageBoxButtons.YesNoCancel,MessageBoxIcon.Question);
                if(ask==DialogResult.Cancel||ask==DialogResult.Yes&&!SaveNow()){e.Cancel=true;return;}
            }
            closing=true;signal.Stop();Enabled=false;loop.End();e.Cancel=true;
        }
        base.OnFormClosing(e);
    }
    protected override bool ProcessCmdKey(ref Message msg,Keys keys){
        if(keys==Keys.F1&&owner!=null){if((msg.LParam.ToInt64()&(1L<<30))==0)owner.RequestShot();return true;}
        return base.ProcessCmdKey(ref msg,keys);
    }
    protected override void WndProc(ref Message m){
        if(m.Msg==0x218&&m.WParam==4)loop?.Release();
        if(m.Msg==0x11||m.Msg==0x16)loop?.End();
        base.WndProc(ref m);
    }
    protected override void Dispose(bool disposing){
        if(disposing){signal.Dispose();localF1.Dispose();help.Dispose();}
        base.Dispose(disposing);
    }
    void DrawSurface(Graphics g){
        var r=view.Data;
        using(var bg=new LinearGradientBrush(new Rectangle(0,0,960,620),Hex(0x1C2C48),Hex(0x111C31),72f))g.FillRectangle(bg,0,0,961,621);
        using(var bg=new LinearGradientBrush(new Rectangle(0,0,960,64),Caption,Hex(0x1B304A),90f))g.FillRectangle(bg,0,0,960,64);
        Line(g,Light,0,63,960,63);
        TextBox(g,"风扇控制",22,0,90,64,19,Ink,true);
        Badge(g,status,113,21,88,view.Pending?Rust:Active?Green:Watch,!Active&&!view.Pending,Active?"dot":"eye");
        void Temperature(string name,int x,double? val){
            PanelFace(g,x,12,144,40,10,Hex(0x304F70),Hex(0x203954),Hex(0x3B5875));
            TextBox(g,name,x+11,12,72,40,12.5f,Hex(0xCBDCEC));
            TextBox(g,val.HasValue?$"{val:0}":"—",x+78,12,40,40,21,Ink,true,true,StringAlignment.Center);
            TextBox(g,"°C",x+117,14,26,40,13,Muted,true,true);
        }
        Temperature("CPU 封装",632,r?.Cpu);Temperature("GPU 核心",789,r?.Gpu);
        void Section(int x,int w,int h,string name){
            PanelFace(g,x,80,w,436,14,Hex(0x253756),Hex(0x1B2942),Light,false,true);
            var s=g.Save();using var clip=Round(x,80,w,436,14);g.SetClip(clip,CombineMode.Intersect);
            using var top=new LinearGradientBrush(new Rectangle(x,80,w,h),Color.FromArgb(47,Rust),Color.FromArgb(17,Rust),90f);
            g.FillRectangle(top,x,80,w,h);Line(g,Color.FromArgb(87,Rust),x,80+h,x+w,80+h);
            Bar(g,x+1,96,20,Rust);
            TextBox(g,name,x+19,92,w-40,28,16,Ink,true);g.Restore(s);
        }
        Section(20,372,66,"散热分组");Section(408,536,52,"调速曲线");
        string device=r==null?"正在读取设备…":r.Graphics+"  ·  "+r.Board;
        TextBox(g,device,39,116,342,21,11.5f,Muted);
        void Well(int x,int y,int w,int h)=>PanelFace(g,x,y,w,h,10,Hex(0x111C2F),Hex(0x16233A),Hex(0x0D182A),true);
        void Group(int y,int h,string name,Color color){
            Well(41,y,330,h);Bar(g,42,y+11,h-22,color);TextBox(g,name,53,y+9,142,24,13.5f,Ink,true);
        }
        var fans=r?.Fans??[];
        var gpuFans=fans.Where(x=>x.Gpu).ToArray();
        TextBox(g,"当前转速",250,154,62,25,11,Sub,false,false,StringAlignment.Far);
        TextBox(g,"实际占比",310,154,52,25,11,Sub,false,false,StringAlignment.Far);
        Group(181,94,"显卡",Watch);
        TextBox(g,"核心温度",98,190,55,24,11.5f,Muted);
        TextBox(g,Deg(r?.Gpu),149,190,58,24,14,Blue,true,true);
        Badge(g,gpuFans.Length>0&&gpuFans.All(x=>x.Automatic)?"显卡自动温控 · 仅监测":"显卡仅监测",211,192,149,Watch,false,"eye");
        void Speed(Channel? fan,int y,string label){
            TextBox(g,label,53,y,90,24,13,Muted);
            TextBox(g,fan?.Rpm is int rpm?$"{rpm:N0}":"—",223,y,65,24,14,Ink,true,true,StringAlignment.Far);
            TextBox(g,"RPM",287,y+1,32,24,10.5f,Sub,false,true);
            TextBox(g,fan?.Duty is int duty?$"{duty}":"—",312,y,40,24,14,Ink,true,true,StringAlignment.Far);
            TextBox(g,"%",351,y+1,18,24,10.5f,Sub,false,true);
        }
        Speed(gpuFans.ElementAtOrDefault(0),216,"风扇 A");
        Speed(gpuFans.ElementAtOrDefault(1),242,"风扇 B");
        var board=fans.Where(f=>!f.Gpu).ToArray();
        Group(284,213,"主板风扇",Green);
        int singles=groups.Count(x=>x.Role!=FanRole.Shared);
        int linked=groups.Where(x=>x.Role==FanRole.Shared).Sum(g=>g.Members.Length);
        TextBox(g,$"独立 {singles}  ·  联动 {linked}",133,293,124,24,12,Muted);
        if(board.Length<=4)Badge(g,Active?"调速中":"仅监测",275,295,82,Active?Green:Watch,false,"dot");
        if(board.Length==0)TextBox(g,"等待主板转速和控制通道",54,352,290,44,13,Muted);
        int row=0;
        foreach(var fan in board.Skip(page*4).Take(4)){
            int y=322+row++*42;
            bool current=fan.Eligible&&fan.Key==Selected?.Key;
            if(current){
                using var slot=Round(49,y,315,40,7);
                using var shade=new SolidBrush(Color.FromArgb(24,Blue));g.FillPath(shade,slot);
            }
            bool running=view.Targets.TryGetValue(fan.Id,out int goal);
            Speed(fan,y+7,fan.Name);
            string mode=fan.Role==FanRole.Shared?"联动":"独立";
            string label=!fan.Eligible?"只读":running?$"{mode} {goal}%":Active||!settings.For(fan.Key).Included?"主板自动":mode;
            TextBox(g,label,142,y+7,82,24,11.5f,running?Green:current?Blue:Sub);
        }
        PanelFace(g,717,91,206,32,8,Hex(0x30466A),Surface,groups.Length==0?Hex(0x466479):Hex(0x39768B));
        string input=Selected?.Role==FanRole.Cpu||r?.UsesGpu==false?"CPU 温度":"CPU 与显卡的较高温度";
        TextBox(g,(Selected?.Role==FanRole.Shared?"联动":"独立")+"调速 · "+input,427,134,308,36,12,Muted);
        Badge(g,forecast,749,141,174,Watch,true);
        Well(429,173,494,166);
        var valid=Current.Line.Error()==null;
        DrawCurve(g,valid?Current.Line:null,Source(r));
        TextBox(g,"温度 °C",427,351,68,30,12,Muted);
        TextBox(g,"转速 %",427,389,68,30,12,Muted);
        TextBox(g,hint,427,422,494,28,11.6f,valid?Muted:Rust);
        PanelFace(g,20,528,920,72,14,Hex(0x253756),Hex(0x1B2942),Light,false,true);
        var info=messageColor==Muted?Rust:messageColor;
        using(var pen=new Pen(info,1.35f))g.DrawEllipse(pen,41,557,14,14);
        Line(g,info,48,563,48,568,1.6f);Line(g,info,48,560,48,560.3f,1.6f);
        TextBox(g,message,66,536,716,56,12.8f,messageColor,false,false,StringAlignment.Near,true);
    }
    static void DrawCurve(Graphics g,Curve? curve,double? temperature){
        static float X(double t)=>476f+(float)Math.Clamp(t,0,100)*4.21f;
        static float Y(int n)=>310f-1.2f*n;
        for(int n=0;n<=100;n+=25){
            float y=Y(n);Line(g,Color.FromArgb(31,Muted),476,y,897,y);
            TextBox(g,$"{n}%",433,(int)y-10,36,20,11,Sub,false,true,StringAlignment.Far);
        }
        for(int n=0;n<=100;n+=20)TextBox(g,$"{n}°",(int)X(n)-21,314,42,21,11,Sub,false,true,StringAlignment.Center);
        if(curve==null)return;
        PointF[] points=[..curve.Degrees.Select((v,i)=>new PointF(X(v),Y(curve.Percent[i]))),new(X(100),Y(100))];
        using var fill=new LinearGradientBrush(new Rectangle(476,190,421,121),Color.FromArgb(76,Blue),Color.FromArgb(1,Blue),90f);
        g.FillPolygon(fill,(PointF[])[..points,new(897,310),new(476,310)]);
        using var glow=new Pen(Color.FromArgb(36,Blue),6){LineJoin=LineJoin.Round};
        using var stroke=new Pen(Blue,2.3f){LineJoin=LineJoin.Round};
        g.DrawLines(glow,points);g.DrawLines(stroke,points);
        foreach(var point in points.Take(5)){
            var area=new RectangleF(point.X-5,point.Y-5,10,10);
            using var knob=new LinearGradientBrush(area,Color.White,Hex(0x29A9C4),65f);
            using var rim=new Pen(Color.FromArgb(182,Dark),1.3f);
            g.FillEllipse(knob,area);g.DrawEllipse(rim,area);
            g.FillEllipse(Brushes.White,point.X-2,point.Y-3,2.8f,2.8f);
        }
        if(temperature is double t){
            float x=X(t),y=Y(curve.At(t));
            using var marker=new Pen(Green,1.35f){DashStyle=DashStyle.Dash};
            using var dot=new SolidBrush(Green);using var halo=new SolidBrush(Color.FromArgb(48,Green));
            g.DrawLine(marker,x,188,x,310);
            g.FillEllipse(halo,x-11,y-11,22,22);g.FillEllipse(Brushes.White,x-7,y-7,14,14);g.FillEllipse(dot,x-5,y-5,10,10);
        }
    }
}
