using System;
using System.Diagnostics;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
namespace StartupGuard {
// Only the current process's own token is used. No changes to Windows policy or accounts.
internal static class LeastPrivilege{
    [StructLayout(LayoutKind.Sequential)]struct SidAttributes{public IntPtr Sid;public uint Attributes;}
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]struct Startup{
        public int cb; public string reserved,desktop,title;public uint x,y,width,height,xchars,ychars,attr,flags;public short show,res2;public IntPtr resptr,stdin,stdout,stderr;
    }
    [StructLayout(LayoutKind.Sequential)]struct Child{public IntPtr Process,Thread;public uint Pid,Tid;}
    [DllImport("kernel32.dll")]static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll")]static extern bool CloseHandle(IntPtr h);
    [DllImport("advapi32.dll",SetLastError=true)]static extern bool OpenProcessToken(IntPtr process,uint access,out IntPtr t);
    [DllImport("advapi32.dll",SetLastError=true)]static extern bool CreateRestrictedToken(IntPtr orig,uint flags,uint count,[In]SidAttributes[] sids,uint p,IntPtr del,uint n,IntPtr restrict,out IntPtr reduced);
    [DllImport("advapi32.dll",SetLastError=true)]static extern bool SetTokenInformation(IntPtr token,int kind,ref SidAttributes data,int len);
    [DllImport("advapi32.dll",SetLastError=true)]static extern bool GetTokenInformation(IntPtr token,int kind,IntPtr data,int len,out int size);
    [DllImport("advapi32.dll",SetLastError=true,CharSet=CharSet.Unicode)]static extern bool CreateProcessAsUser(IntPtr token,string image,StringBuilder cmd,IntPtr proc,IntPtr thread,bool inherit,uint flags,IntPtr env,string dir,ref Startup startup,out Child child);
    static void Verify(bool ok,string operation="Query"){if(!ok)throw new Win32Exception(Marshal.GetLastWin32Error(),operation+" "+Marshal.GetLastWin32Error());}
    static IntPtr Ptr(SecurityIdentifier sid){
        var bytes=new byte[sid.BinaryLength];sid.GetBinaryForm(bytes,0);
        var ptr=Marshal.AllocHGlobal(bytes.Length);Marshal.Copy(bytes,0,ptr,bytes.Length);return ptr;
    }
    public static int Integrity(){
        IntPtr token=IntPtr.Zero,buf=IntPtr.Zero;
        try{Verify(OpenProcessToken(GetCurrentProcess(),8,out token));int len=0;GetTokenInformation(token,25,IntPtr.Zero,0,out len);
            buf=Marshal.AllocHGlobal(len);Verify(GetTokenInformation(token,25,buf,len,out len));
            var sid=new SecurityIdentifier(Marshal.ReadIntPtr(buf));return Int32.Parse(sid.Value.Substring(sid.Value.LastIndexOf('-')+1));
        }finally{if(token!=IntPtr.Zero)CloseHandle(token);if(buf!=IntPtr.Zero)Marshal.FreeHGlobal(buf);}
    }
    public static bool RelaunchIfNeeded(string[] args){
        if(!Util.Elevated()&&Integrity()<=8192)return false;
        if(Array.IndexOf(args,"--user")>=0)throw new InvalidOperationException("无法进入普通权限模式");
        var medium=new SecurityIdentifier("S-1-16-8192");
        var deny=new[]{new SidAttributes{Sid=Ptr(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid,null))}};
        var label=new SidAttributes{Sid=Ptr(medium),Attributes=0x20};
        IntPtr token=IntPtr.Zero,reduced=IntPtr.Zero;
        try{
            Verify(OpenProcessToken(GetCurrentProcess(),0x008B,out token),"open own token");
            Verify(CreateRestrictedToken(token,1,1,deny,0,IntPtr.Zero,0,IntPtr.Zero,out reduced),"restrict");
            Verify(SetTokenInformation(reduced,25,ref label,Marshal.SizeOf(typeof(SidAttributes))+medium.BinaryLength),"medium");
            var si=new Startup{cb=Marshal.SizeOf(typeof(Startup))};Child child;
            string exe=System.Reflection.Assembly.GetEntryAssembly().Location;
            var cmd=new StringBuilder("\""+exe+"\" --user"+(Array.IndexOf(args,"--tray")>=0?" --tray":""));
            Verify(CreateProcessAsUser(reduced,exe,cmd,IntPtr.Zero,IntPtr.Zero,false,0,IntPtr.Zero,AppDomain.CurrentDomain.BaseDirectory,ref si,out child),"launch");
            CloseHandle(child.Process);CloseHandle(child.Thread);return true;
        }finally{
            if(reduced!=IntPtr.Zero)CloseHandle(reduced);if(token!=IntPtr.Zero)CloseHandle(token);
            Marshal.FreeHGlobal(deny[0].Sid);Marshal.FreeHGlobal(label.Sid);
        }
    }
}
}
