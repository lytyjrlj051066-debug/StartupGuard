using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Xml.Linq;
using Microsoft.Win32;
using System.Management;
using System.Runtime.InteropServices;
namespace StartupGuard {
internal sealed partial class Sources {
    sealed class Service {
        public string Key,Name,Command,Path,Extra,Account;public int Start,Type;public bool Delay,Trigger,Driver;public string[] Deps;
    }
    public static void ServicesScan(Batch svc,Batch drivers){
        var all=new Dictionary<string,Service>(StringComparer.OrdinalIgnoreCase);int denied=0;
        using(var root=Registry.LocalMachine.OpenSubKey(Services)){
            if(root==null)throw new IOException();
            foreach(var name in root.GetSubKeyNames()){
                try{using(var k=root.OpenSubKey(name)){
                    if(k==null)continue;
                    int type=Num(k,"Type",0), start=Num(k,"Start",-1);bool driver=(type&11)!=0;
                    if(start<0||start>4||((type&0x30)==0&&!driver))continue;
                    string display=Val(k,"DisplayName");if(String.IsNullOrWhiteSpace(display)||display.StartsWith("@"))display=name;
                    string command=Val(k,"ImagePath");if(command==""&&driver)command=@"System32\drivers\"+name+".sys";
                    var s=new Service{Key=name,Name=display,Type=type,Start=start,Driver=driver,Delay=Num(k,"DelayedAutoStart",0)!=0,Command=command,Path=Util.Target(command),Account=Val(k,"ObjectName"),Extra="",Deps=k.GetValue("DependOnService") as string[]??new string[0]};
                    all[name]=s;
                    if(!driver){
                        if(start==3||start==2)try{
                            using(var trig=k.OpenSubKey("TriggerInfo")){
                                if(trig!=null)foreach(string sub in trig.GetSubKeyNames())using(var child=trig.OpenSubKey(sub)){
                                    if(Num(child,"Action",0)==1){s.Trigger=true;break;}
                                }
                            }
                        }catch{svc.Warn("部分服务触发条件不可读",false);svc.Protected.Add(Util.Hash("3|"+name.ToUpperInvariant()));}
                        if(Util.SharedHost(s.Path))try{using(var par=k.OpenSubKey("Parameters")){
                            var dll=Val(par,"ServiceDll");if(dll!=""){s.Extra="服务模块  "+Util.CleanPath(dll);s.Path=Util.CleanPath(dll);s.Command=command+"   [模块] "+dll;}
                        }}catch{svc.Warn("部分服务模块不可读",false);}
                    }
                }}catch{denied++;svc.Protected.Add(Util.Hash("3|"+name.ToUpperInvariant()));drivers.Protected.Add(Util.Hash("4|"+name.ToUpperInvariant()));}
            }
        }
        if(denied>0){svc.Warn(denied+" 个服务或驱动注册项读取不全",false);drivers.Warn(denied+" 个服务或驱动注册项读取不全",false);}
        var needed=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var todo=new Queue<string>(all.Values.Where(s=>s.Start<=2).Select(s=>s.Key));
        while(todo.Count>0){string key=todo.Dequeue();Service s;if(!all.TryGetValue(key,out s))continue;foreach(var dep in s.Deps)if(needed.Add(dep))todo.Enqueue(dep);}
        foreach(var s in all.Values){
            bool dep=needed.Contains(s.Key);
            if(!s.Driver && s.Start==3&&!s.Trigger&&!dep){
                // Keep only the identity and mode so switching an existing service to auto
                // doesn't look like a newly installed service. Do not list manual-only entries.
                var manual=Entry.Create(3,s.Key,s.Name,"手动","普通手动服务",@"HKLM\"+Services+"\\"+s.Key,"计算机","","");
                manual.Dormant=true;svc.Add(manual);continue;
            }
            string state=s.Start==4?Util.Disabled:s.Start==3?Util.Conditional:Util.On;
            string when=s.Start==0?"引导阶段":s.Start==1?"系统初始化":s.Start==2?(s.Delay?"自动 · 延迟":"自动启动"):s.Start==4?"当前已停用":dep?"由启动服务依赖":s.Trigger?"服务事件触发":"设备或按需加载";
            string detail=Util.Join(s.Key,s.Extra,s.Trigger?"已配置启动触发器":"",dep?"有启动依赖":"",s.Driver&&s.Start==3?"按需驱动不一定在本次开机加载":"");
            var b=s.Driver?drivers:svc;
            var e=Entry.Create(b.Index,s.Key,s.Name,state,when,@"HKLM\"+Services+"\\"+s.Key,s.Account==""?"计算机":s.Account,s.Command,s.Path,detail,s.Type+"|"+s.Trigger+"|"+String.Join("|",s.Deps));
            b.Add(e);
        }
    }
    void Shell(Batch b){
        foreach(bool cu in new[]{true,false})foreach(bool wow in new[]{false,true}){
            string path=(wow?@"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\":Cv)+@"Shell Extensions\Approved";
            try{using(var k=Hive(cu).OpenSubKey(path)){
                if(k==null)continue;
                foreach(string cls in k.GetValueNames()){
                    Guid guid;if(!Guid.TryParse(cls,out guid))continue;
                    string name=Val(k,cls),p="",status=Util.Listed;
                    string key=(wow?@"Wow6432Node\CLSID\":@"CLSID\")+cls;
                    using(var c=Registry.ClassesRoot.OpenSubKey(key)){
                        if(c!=null){if(name=="")name=Val(c,"");using(var server=c.OpenSubKey("InprocServer32"))p=Val(server,"");}
                    }
                    foreach(var h in new[]{Registry.CurrentUser,Registry.LocalMachine})using(var stop=h.OpenSubKey(Cv+@"Shell Extensions\Blocked"))if(stop!=null&&stop.GetValue(cls)!=null)status=Util.Disabled;
                    string origin=Root(cu)+path+" / "+cls;
                    b.Add(Entry.Create(8,origin,name==""?cls:name,status,"外壳按需加载",origin,Util.Scope(cu),p,p,Util.Join(wow?"32 位":"64 位","外壳扩展登记表，不能证明已经加载")));
                }
            }}catch(Exception e){b.Error("扩展列表",e);}
        }
    }
    void Wmi(Batch b){
        var options=new EnumerationOptions{Timeout=TimeSpan.FromSeconds(6),ReturnImmediately=false,Rewindable=false};
        using(var query=new ManagementObjectSearcher(new ManagementScope(@"\\.\root\subscription"),new ObjectQuery("SELECT * FROM __FilterToConsumerBinding"),options))
        using(var results=query.Get()){
            foreach(ManagementObject item in results)using(item){
                string consumer=Convert.ToString(item["Consumer"]),filter=Convert.ToString(item["Filter"]);
                var cp=new ManagementPath(consumer);var fp=new ManagementPath(filter);
                if(!Here(cp)||!Here(fp)){b.Warn("外部订阅引用已跳过");continue;}
                string name=cp.ClassName,cmd="",p="",trigger="",detail="";
                using(var c=new ManagementObject(new ManagementScope(@"\\.\root\subscription"),new ManagementPath(cp.RelativePath),null))
                using(var f=new ManagementObject(new ManagementScope(@"\\.\root\subscription"),new ManagementPath(fp.RelativePath),null)){
                    c.Get();f.Get();name=Property(c,"Name");trigger=Property(f,"Name");
                    if(cp.ClassName.Equals("CommandLineEventConsumer",StringComparison.OrdinalIgnoreCase)){cmd=Property(c,"CommandLineTemplate");p=Property(c,"ExecutablePath");if(p=="")p=Util.Target(cmd);}
                    else if(cp.ClassName.Equals("ActiveScriptEventConsumer",StringComparison.OrdinalIgnoreCase)){p=Property(c,"ScriptFileName");cmd=p;detail="脚本内容不展示";detail+=" / "+Property(c,"ScriptingEngine");}
                    string description=Util.Join(cp.ClassName,detail,Property(f,"Query"));
                    b.Add(Entry.Create(6,cp.RelativePath+"|"+fp.RelativePath,name,Util.Conditional,"WMI 事件",@"root\subscription  /  "+trigger+" → "+name,"计算机",cmd,p,description,description+Util.Hash(Property(c,"ScriptText"))));
                }
            }
        }
    }
    static string Property(ManagementObject m,string key){try{return Convert.ToString(m[key]);}catch{return "";}}
    static bool Here(ManagementPath p){return String.IsNullOrEmpty(p.Server)||p.Server=="."||String.Equals(p.Server,Environment.MachineName,StringComparison.OrdinalIgnoreCase);}
    sealed class Manifest { public long Ticks;public List<string[]> Rows; }
    readonly Dictionary<string,Manifest> manifestCache=new Dictionary<string,Manifest>(StringComparer.OrdinalIgnoreCase);
    void Packages(Batch b){
        int missed=0,states=0,retired=0,read=0;
        using(var installed=Registry.LocalMachine.OpenSubKey(Repo+@"PackageRepository\Packages"))
        using(var root=Registry.CurrentUser.OpenSubKey(Repo+@"Repository\Packages")){
            if(root==null){b.Warn("未找到本用户的应用包仓库");return;}
            foreach(string package in root.GetSubKeyNames())try{
                string[] bits=package.Split('_');if(bits.Length<5)continue;
                string family=bits[0]+"_"+bits[bits.Length-1];string folder;
                using(var k=root.OpenSubKey(package))folder=Val(k,"PackageRootFolder");
                string actual="";
                if(installed!=null)using(var active=installed.OpenSubKey(package))actual=Val(active,"Path");
                string path="";
                if(Util.Local(actual))path=Path.Combine(actual,"AppxManifest.xml");
                if((path==""||!File.Exists(path))&&Util.Local(folder))path=Path.Combine(folder,"AppxManifest.xml");
                if(path==""||!File.Exists(path)){
                    if(actual==""&&installed!=null){retired++;continue;}
                    missed++;continue;
                }
                if(!Util.Local(folder))folder=Util.Dir(path);
                var manifest=new FileInfo(path);
                read++;
                Manifest cached;
                if(!manifestCache.TryGetValue(path,out cached)||cached.Ticks!=manifest.LastWriteTimeUtc.Ticks){
                    cached=new Manifest{Ticks=manifest.LastWriteTimeUtc.Ticks,Rows=new List<string[]>()};
                    XElement xml;using(var r=new StreamReader(path,true))xml=Util.Xml(r);
                    foreach(var item in xml.Descendants().Where(e=>e.Name.LocalName=="StartupTask")){
                        string id=Util.Attr(item,"TaskId");if(id=="")continue;
                        var ext=item.Ancestors().FirstOrDefault(n=>n.Name.LocalName=="Extension");var app=item.Ancestors().FirstOrDefault(n=>n.Name.LocalName=="Application");
                        string exe=Util.Attr(ext,"Executable");if(exe=="")exe=Util.Attr(app,"Executable");
                        string name=Util.Attr(item,"DisplayName");if(name==""||name.StartsWith("ms-resource:",StringComparison.OrdinalIgnoreCase))name=bits[0];
                        cached.Rows.Add(new[]{id,name,exe,Util.Attr(item,"Enabled"),Util.Attr(ext,"EntryPoint")});
                    }
                    manifestCache[path]=cached;
                }
                foreach(var row in cached.Rows){
                    string state=Util.Unknown;int val=-1;
                    try{using(var st=Registry.CurrentUser.OpenSubKey(Repo+@"SystemAppData\"+family+"\\"+row[0]))val=Num(st,"State",-1);}catch{states++;}
                    if(val==0||val==1||val==3)state=Util.Disabled;if(val==2||val==4)state=Util.On;
                    string file=row[2]==""?"":Path.Combine(folder,row[2]);
                    b.Add(Entry.Create(5,family+"|"+row[0],row[1],state,"登录时",path+" / "+row[0],"当前用户",file,file,Util.Join(family,"任务 ID  "+row[0],val<0?"未读到系统开关":"系统开关推断  "+val,row[4]),row[3]+"|"+row[4]));
                }
            }catch{missed++;}
        }
        b.Info.Note+=" 已读 "+read+" 份清单，另有 "+retired+" 条无匹配安装记录且无清单的包记录未计入。";
        if(missed!=0)b.Warn(missed+" 份应用清单未读到");
        if(states>0)b.Warn("部分应用开关不可读",false);
    }
}
}
