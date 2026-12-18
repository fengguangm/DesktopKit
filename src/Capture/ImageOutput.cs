using System.Buffers.Binary;
using System.ComponentModel;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace DesktopKit.Capture;

internal static class ImageOutput
{
    // Do not make clipboard data depend on an overlay window or on delayed rendering.
    [DllImport("user32.dll",SetLastError=true)] static extern bool OpenClipboard(nint owner);
    [DllImport("user32.dll",SetLastError=true)] static extern bool EmptyClipboard();
    [DllImport("user32.dll")] static extern bool CloseClipboard();
    [DllImport("user32.dll",SetLastError=true)] static extern nint SetClipboardData(uint format,nint data);
    [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)] static extern uint RegisterClipboardFormat(string name);
    [DllImport("kernel32.dll",SetLastError=true)] static extern nint GlobalAlloc(uint flags,nuint length);
    [DllImport("kernel32.dll",SetLastError=true)] static extern nint GlobalLock(nint h);
    [DllImport("kernel32.dll")] static extern bool GlobalUnlock(nint h);
    [DllImport("kernel32.dll")] static extern nint GlobalFree(nint h);
    const uint DibV5=17;

    sealed class Block:IDisposable
    {
        nint memory;
        public Block(byte[] bytes){
            memory=GlobalAlloc(2,(nuint)bytes.Length); // GMEM_MOVEABLE
            if(memory==0)throw new OutOfMemoryException();
            try{
                nint p=GlobalLock(memory);
                if(p==0)throw new Win32Exception();
                try { Marshal.Copy(bytes,0,p,bytes.Length); }
                finally{GlobalUnlock(memory);}
            }catch{Dispose();throw;}
        }
        public bool Send(uint kind){
            if(memory==0||SetClipboardData(kind,memory)==0)return false;
            memory=0;return true; // ownership transferred to Windows
        }
        public void Dispose(){if(memory!=0){GlobalFree(memory);memory=0;}}
    }

    public static byte[] Png(Bitmap area)
    {
        using var ms=new MemoryStream();
        area.Save(ms,ImageFormat.Png);
        return ms.ToArray();
    }
    public static byte[] Dib(Bitmap area)
    {
        const int header=124;
        int stride=checked(area.Width*4),length=checked(stride*area.Height);
        var dib=new byte[checked(header+length)];
        void Field(int offset,uint value)=>BinaryPrimitives.WriteUInt32LittleEndian(dib.AsSpan(offset,4),value);
        Field(0,header);Field(4,(uint)area.Width);Field(8,(uint)area.Height);
        Field(12,(32u<<16)|1u); // 1 plane, 32 bits
        Field(16,3);Field(20,(uint)length); // BI_BITFIELDS
        Field(40,0x00FF0000);Field(44,0x0000FF00);Field(48,0x000000FF);Field(52,0xFF000000);
        Field(56,0x73524742);Field(108,4); // sRGB, LCS_GM_IMAGES
        var pixels=area.LockBits(new Rectangle(Point.Empty,area.Size),ImageLockMode.ReadOnly,PixelFormat.Format32bppRgb);
        try{
            for(int y=0;y<area.Height;y++){
                int offset=header+(area.Height-1-y)*stride;
                Marshal.Copy(pixels.Scan0+y*pixels.Stride,dib,offset,stride);
                for(int x=offset+3;x<offset+stride;x+=4)dib[x]=255;
            }
        }finally{area.UnlockBits(pixels);}
        return dib;
    }

    // The bitmap belongs to this operation only. Cancellation prevents a late clipboard overwrite.
    public static async Task<string?> CopyAsync(nint owner, Bitmap area,CancellationToken ct)
    {
        (byte[] png,byte[] dib)=await Task.Run(()=>{
            using(area){ct.ThrowIfCancellationRequested();return (Png(area),Dib(area));}
        });
        ct.ThrowIfCancellationRequested();
        uint format=RegisterClipboardFormat("PNG");
        if(format==0||owner==0)throw new Win32Exception();
        using var pngMemory=new Block(png);
        using var dibMemory=new Block(dib);
        for(int attempt=0;attempt<8;attempt++){
            ct.ThrowIfCancellationRequested();
            if(OpenClipboard(owner)){
                try{
                    if(!EmptyClipboard())return "无法写入剪贴板，请重试";
                    bool first=pngMemory.Send(format);
                    bool second=dibMemory.Send(DibV5);
                    if(first&&second)return null;
                    return first||second?"仅写入一种图片格式，请重新复制":"未能写入图片，请重新复制";
                }finally{CloseClipboard();}
            }
            if(attempt<7)await Task.Delay(40,ct);
        }
        return "剪贴板正在使用中，请再按 Ctrl+C";
    }

    public static void SavePng(Bitmap area,string filename,CancellationToken ct)
    {
        string parent=Path.GetDirectoryName(filename)??throw new ArgumentException("保存目录无效");
        string temp=Path.Combine(parent,".DesktopKit-"+Guid.NewGuid().ToString("N")+".tmp");
        try{
            ct.ThrowIfCancellationRequested();
            using(var file=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                area.Save(file,ImageFormat.Png);file.Flush(true);
            }
            ct.ThrowIfCancellationRequested();
            File.Move(temp,filename,true);
        } finally {if(File.Exists(temp))File.Delete(temp);}
    }
}
