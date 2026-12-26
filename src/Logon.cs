using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using Microsoft.Win32;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
namespace StartupGuard {
internal sealed partial class Sources {
    public const string Cv=@"SOFTWARE\Microsoft\Windows\CurrentVersion\",Nt=@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\", Approved=Cv+@"Explorer\StartupApproved\",Services=@"SYSTEM\CurrentControlSet\Services";
    public const string Repo=@"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\";
    public static RegistryKey Hive(bool cu){return cu?Registry.CurrentUser:Registry.LocalMachine;}
    static string Root(bool cu){return cu?@"HKCU\":@"HKLM\";}
    static string Val(RegistryKey k,string name){
        if(k==null)return "";object v=k.GetValue(name,"",RegistryValueOptions.DoNotExpandEnvironmentNames);
        if(v is string[])return String.Join(" | ",(string[])v);
        return Convert.ToString(v)??"";
    }
    static int Num(RegistryKey k,string id,int def){int n;return Int32.TryParse(Val(k,id),out n)?n:def;}
    static void Release(object o){if(o!=null&&Marshal.IsComObject(o))try{Marshal.ReleaseComObject(o);}catch{}}
    public static string Flag(byte[] bytes){
        if(bytes==null)return Util.On;
        if(bytes.Length<4)return Util.Unknown;
        uint n=BitConverter.ToUInt32(bytes,0);
        return n==2||n==6?Util.On:n==3||n==7?Util.Disabled:Util.Unknown;
    }
    static string ApprovedState(Batch b,bool cu,string sub,string id,out string reason){
        reason="";try{
            foreach(bool user in cu?new[]{true}:new[]{true,false}){
                using(var k=Hive(user).OpenSubKey(Approved+sub)){
                    if(k==null)continue;
                    var raw=k.GetValue(id);if(raw==null)continue;var bytes=raw as byte[];
                    reason="StartupApproved / "+(user?"当前用户":"计算机")+" / "+sub+" / "+(bytes!=null&&bytes.Length>=4?BitConverter.ToUInt32(bytes,0).ToString():"未知");
                    return bytes==null?Util.Unknown:Flag(bytes);
                }
            }
            reason="未发现对应的禁用标记，按注册配置推断";return Util.On;
        }catch(Exception ex){reason=Util.Err(ex);b.Warn("部分启动开关不可读",false);return Util.Unknown;}
    }
    static void ReadValues(Batch b,bool cu,string path,string when,string flag,string type){
        try{
            using(var key=Hive(cu).OpenSubKey(path,false)){
                if(key==null)return;
                foreach(string name in key.GetValueNames()){
                    string cmd=Val(key,name);if(String.IsNullOrWhiteSpace(cmd))continue;
                    string where=Root(cu)+path+"  /  "+name;
                    string evidence="";var state=flag==""?Util.On:ApprovedState(b,cu,flag,name,out evidence);
                    b.Add(Entry.Create(b.Index,where,name,state,when,where,Util.Scope(cu),cmd,null,Util.Join(type,evidence)));
                }
            }
        }catch(Exception e){b.Error(Root(cu)+path,e);}
    }
    void RegistryItems(Batch b){
        foreach(bool cu in new[]{true,false}){
            foreach(string root in new[]{Cv,@"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\"}){
                ReadValues(b,cu,root+"Run","登录时",root==Cv?"Run":"Run32",root==Cv?"Run":"Run 32 位");
                ReadValues(b,cu,root+"RunOnce","下次符合条件时","","RunOnce · 一次性入口");
                ReadValues(b,cu,root+"RunServices","兼容启动项","","RunServices · 旧版声明");
                ReadValues(b,cu,root+"RunServicesOnce","兼容启动项","","RunServicesOnce · 旧版声明");
                string parent=root+"RunOnceEx";
                try{using(var p=Hive(cu).OpenSubKey(parent)){
                    if(p!=null)foreach(var sub in p.GetSubKeyNames())using(var k=p.OpenSubKey(sub)){
                        if(k==null)continue;foreach(string n in k.GetValueNames().Where(x=>x!="")){
                            var origin=Root(cu)+parent+"\\"+sub+" / "+n;
                            b.Add(Entry.Create(0,origin,Util.Join(Val(k,""),n),Util.Listed,"下次符合条件时",origin,Util.Scope(cu),Val(k,n),null,"RunOnceEx"));
                        }
                    }
                }}catch(Exception e){b.Error("RunOnceEx",e);}
            }
            ReadValues(b,cu,Cv+@"Policies\Explorer\Run","策略登录时","","登录策略");
        }
    }
    [ComImport,Guid("00021401-0000-0000-C000-000000000046")]class ShellLinkClass{}
    [ComImport,InterfaceType(ComInterfaceType.InterfaceIsIUnknown),Guid("000214F9-0000-0000-C000-000000000046")]
    interface IShellLink {
        void GetPath([Out,MarshalAs(UnmanagedType.LPWStr)]StringBuilder path,int max,IntPtr info,int flags);
        void GetIDList(out IntPtr pidl);void SetIDList(IntPtr pidl);
        void GetDescription(IntPtr s,int n);void SetDescription(IntPtr s);void GetWorkingDirectory(IntPtr s,int n);void SetWorkingDirectory(IntPtr s);
        void GetArguments([Out,MarshalAs(UnmanagedType.LPWStr)]StringBuilder args,int n);
        void SetArguments(IntPtr args);void GetHotkey(out short key);void SetHotkey(short key);
        void GetShowCmd(out int cmd);void SetShowCmd(int cmd);
        void GetIconLocation([Out,MarshalAs(UnmanagedType.LPWStr)]StringBuilder path,int n,out int index);
    }
    public static string LinkIcon(string path,out int index){
        object obj=new ShellLinkClass();try{
            ((System.Runtime.InteropServices.ComTypes.IPersistFile)obj).Load(path,0);
            var sb=new StringBuilder(32768);((IShellLink)obj).GetIconLocation(sb,sb.Capacity,out index);
            return Util.CleanPath(sb.ToString());
        }finally{Release(obj);}
    }
    public static void ReadLink(string path,out string target,out string args){
        object obj=new ShellLinkClass();try{
            ((System.Runtime.InteropServices.ComTypes.IPersistFile)obj).Load(path,0);
            var sb=new StringBuilder(32768);var link=(IShellLink)obj;link.GetPath(sb,sb.Capacity,IntPtr.Zero,4);target=sb.ToString();
            sb.Clear();link.GetArguments(sb,sb.Capacity);args=sb.ToString();
        }finally{Release(obj);}
    }
    public static string StartPath(bool cu){return Environment.GetFolderPath(cu?Environment.SpecialFolder.Startup:Environment.SpecialFolder.CommonStartup,Environment.SpecialFolderOption.DoNotVerify);}
    public static void Folder(Batch b,string directory,bool cu,bool flags){
        try{
            if(!Util.Local(directory)){b.Warn("非本机启动目录未访问");return;}
            string[] files;try{files=Directory.GetFiles(directory);}catch(DirectoryNotFoundException){return;}
            foreach(string path in files){
                string name=Path.GetFileName(path);if(name.Equals("desktop.ini",StringComparison.OrdinalIgnoreCase)||name.Equals("Thumbs.db",StringComparison.OrdinalIgnoreCase)||name.StartsWith("~$"))continue;
                string p=path,args="",detail="";
                string state=flags?ApprovedState(b,cu,"StartupFolder",name,out detail):Util.On;
                if(path.EndsWith(".lnk",StringComparison.OrdinalIgnoreCase)){
                    try{ReadLink(path,out p,out args);if(p==""){detail=Util.Join(detail,"快捷方式目标未解析");p=path;}}
                    catch(Exception ex){detail=Util.Join(detail,"快捷方式未解析",Util.Err(ex));p=path;b.Warn("部分快捷方式无法解析",false);}
                }
                b.Add(Entry.Create(1,path,Util.NameOnly(name),state,"登录时",path,Util.Scope(cu),("\""+p+"\" "+args).Trim(),p,detail));
            }
        }catch(Exception e){b.Error(Util.Scope(cu),e);}
    }
    void Folders(Batch b){foreach(bool cu in new[]{true,false})Folder(b,StartPath(cu),cu,true);}
    void Login(Batch b){
        foreach(bool cu in new[]{false,true}){
            foreach(var keyName in new[]{Nt+"Winlogon",Nt+"Windows",@"Environment",Cv+@"Policies\System",@"SYSTEM\CurrentControlSet\Control\Session Manager"}){
                if((cu&&keyName.StartsWith("SYSTEM"))||(!cu&&keyName=="Environment"))continue;
                try{using(var k=Hive(cu).OpenSubKey(keyName)){
                    if(k==null)continue;string[] wanted=keyName.EndsWith("Winlogon")?new[]{"Shell","Userinit","Taskman","AppSetup","System","VmApplet"}:
                        keyName.EndsWith("Windows")?new[]{"load","run"}:keyName=="Environment"?new[]{"UserInitMprLogonScript"}:keyName.EndsWith("System")?new[]{"Shell"}:new[]{"BootExecute","SetupExecute","Execute"};
                    foreach(string v in wanted){
                        string cmd=Val(k,v).Trim().TrimEnd(',');if(cmd=="")continue;
                        string location=Root(cu)+keyName+" / "+v;
                        var target=cmd.StartsWith("autocheck autochk",StringComparison.OrdinalIgnoreCase)?Path.Combine(Util.Sys,"autochk.exe"):null;
                        b.Add(Entry.Create(7,location,v,Util.Listed,keyName.StartsWith("SYSTEM")?"系统初始化":"登录阶段",location,Util.Scope(cu),cmd,target,"系统登录或引导配置"));
                    }
                }}catch(Exception ex){b.Error(keyName,ex);}
            }
        }
    }
    void Scripts(Batch b){
        foreach(bool cu in new[]{false,true})foreach(string root in new[]{Cv+@"Group Policy\Scripts\",Cv+@"Group Policy\State\Machine\Scripts\"}){
            if(cu&&root.Contains("Machine"))continue;
            foreach(string kind in new[]{"Startup","Logon"})try{
                using(var k=Hive(cu).OpenSubKey(root+kind)){if(k!=null)ScriptTree(b,k,cu,kind,0);}
            }catch(Exception e){b.Error(kind,e);}
        }
        foreach(var pair in new[]{@"Machine\Scripts",@"User\Scripts"}){
            foreach(string ini in new[]{"scripts.ini","psscripts.ini"}){
                string file=Path.Combine(Util.Sys,"GroupPolicy",pair,ini);
                try{
                    var lines=File.ReadAllLines(file);string section="";var dict=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
                    foreach(var line in lines){
                        if(line.TrimStart().StartsWith("[")){section=line.Trim().Trim('[',']');continue;}
                        if(!section.Equals("Startup",StringComparison.OrdinalIgnoreCase)&&!section.Equals("Logon",StringComparison.OrdinalIgnoreCase))continue;
                        int i=line.IndexOf('=');if(i>0)dict[section+"\\"+line.Substring(0,i).Trim()]=line.Substring(i+1).Trim();
                    }
                    foreach(var item in dict.Where(x=>x.Key.EndsWith("CmdLine",StringComparison.OrdinalIgnoreCase))){
                        string name=item.Key.Substring(0,item.Key.Length-7);string arg;dict.TryGetValue(name+"Parameters",out arg);
                        string kind=name.Split('\\')[0];var path=item.Value;if(!Path.IsPathRooted(path))path=Path.Combine(Util.Dir(file),kind,path);
                        b.Add(Entry.Create(9,file+"|"+name,Util.FileName(path),Util.Listed,kind=="Startup"?"开机时":"登录时",file+"  /  "+item.Key,"本地策略",item.Value+" "+arg,path,kind));
                    }
                }catch(FileNotFoundException){}catch(DirectoryNotFoundException){}catch(Exception e){b.Error("脚本清单",e);}
            }
        }
    }
    void ScriptTree(Batch b,RegistryKey k,bool cu,string kind,int depth){
        string script=Val(k,"Script");if(script!=""){
            b.Add(Entry.Create(9,k.Name,Util.FileName(script),Util.Listed,kind=="Startup"?"开机时":"登录时",k.Name,Util.Scope(cu),script+" "+Val(k,"Parameters"),script,kind));
        }
        if(depth<3)foreach(string sub in k.GetSubKeyNames())using(var c=k.OpenSubKey(sub)){if(c!=null)ScriptTree(b,c,cu,kind,depth+1);}
    }
}
}
