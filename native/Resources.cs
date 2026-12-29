using System;
using System.IO;
using System.Runtime.InteropServices;
using System.ComponentModel;

// 旧版更新器按 Win32 版本资源验包。让两个 Rust 程序使用和窗口相同的图标、版本、DPI 声明。
public static class RouteResources {
    delegate bool Visitor(IntPtr module, IntPtr type, IntPtr name, IntPtr data);
    [DllImport("kernel32",CharSet=CharSet.Unicode)] static extern IntPtr LoadLibraryEx(string p,IntPtr f,int flags);
    [DllImport("kernel32")] static extern bool FreeLibrary(IntPtr h);
    [DllImport("kernel32",CharSet=CharSet.Unicode)] static extern bool EnumResourceNames(IntPtr h,IntPtr type,Visitor callback,IntPtr data);
    [DllImport("kernel32",CharSet=CharSet.Unicode)] static extern IntPtr FindResource(IntPtr h,IntPtr name,IntPtr type);
    [DllImport("kernel32")] static extern IntPtr LoadResource(IntPtr h,IntPtr r);
    [DllImport("kernel32")] static extern IntPtr LockResource(IntPtr r);
    [DllImport("kernel32")] static extern uint SizeofResource(IntPtr h,IntPtr r);
    [DllImport("kernel32",CharSet=CharSet.Unicode,SetLastError=true)] static extern IntPtr BeginUpdateResource(string p,bool clear);
    [DllImport("kernel32",CharSet=CharSet.Unicode,SetLastError=true)] static extern bool UpdateResource(IntPtr h,IntPtr type,IntPtr name,ushort lang,byte[] data,uint len);
    [DllImport("kernel32",CharSet=CharSet.Unicode,SetLastError=true)] static extern bool EndUpdateResource(IntPtr h,bool abort);
    public static void Copy(string source,string dest,string license) {
        var module=LoadLibraryEx(source,IntPtr.Zero,2);
        if(module==IntPtr.Zero)throw new IOException(source);
        var file=BeginUpdateResource(dest,false);
        if(file==IntPtr.Zero)throw new Win32Exception();
        bool ok=false;
        try {
            foreach(int type in new[]{3,14,16,24}) {
                if (!EnumResourceNames(module,(IntPtr)type,delegate(IntPtr h,IntPtr t,IntPtr name,IntPtr unused){
                    var r=FindResource(h,name,t);
                    var bytes=new byte[SizeofResource(h,r)];
                    Marshal.Copy(LockResource(LoadResource(h,r)),bytes,0,bytes.Length);
                    return UpdateResource(file,t,name,0,bytes,(uint)bytes.Length);
                },IntPtr.Zero)) throw new IOException("Resource "+type);
            }
            var text=File.ReadAllBytes(license);
            ok=UpdateResource(file,(IntPtr)10,(IntPtr)101,0,text,(uint)text.Length);
            if(!ok) throw new Win32Exception();
        } finally {
            FreeLibrary(module);
            if(!EndUpdateResource(file,!ok))throw new Win32Exception();
        }
    }
}
