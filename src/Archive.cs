using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.IO;
using System.Web.Script.Serialization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Globalization;
namespace StartupGuard {
internal static class Delta {
    public static Change Compare(Entry old, Entry now,string at,string reason){
        var c=new Change{Before=old,After=now,At=at,Reason=reason,Fields=""};
        if(old==null){now.First=now.Changed=at;c.Kind="新增";c.Fields="首次发现此入口";return c;}
        if(now==null){c.Kind="移除";c.Fields="本次复核未再发现此入口";return c;}
        now.First=old.First;now.Changed=old.Changed;
        var fields=new List<string>();
        bool on=old.State==Util.Disabled && (now.State==Util.On||now.State==Util.Conditional);
        bool off=now.State==Util.Disabled && (old.State==Util.On||old.State==Util.Conditional);
        if(old.State!=now.State && old.State!=Util.Unknown && now.State!=Util.Unknown)fields.Add(old.State+" → "+now.State);
        if(old.Mark!=now.Mark && !(old.Dormant||now.Dormant))fields.Add(String.Equals(old.File,now.File,StringComparison.OrdinalIgnoreCase)?"启动命令或参数":"目标路径");
        if(now.Source==Util.Sources[2]&&now.TaskRules!=null)TaskFacts.Compare(old,now,fields);
        else if(old.Config!=now.Config)fields.Add(old.When==now.When?"配置或作用范围":"触发条件");
        if(old.Name!=now.Name)fields.Add("显示名称");
        if(fields.Count==0)return null;
        now.Changed=at;c.Fields=String.Join("、",fields);
        c.Kind=on?"重新启用":off?"已禁用":"变更";return c;
    }
    public static List<Change> Merge(Dictionary<string,Entry> rows, Batch part, bool baseline,string at,string reason,List<string> removed,List<Entry> saved){
        var changes=new List<Change>();
        foreach(var e in part.Items.Values){
            Entry old;rows.TryGetValue(e.Id,out old);
            if(old!=null && ((e.TaskRules!=null&&e.Stale)||
                (e.State==Util.Unknown && old.State!=Util.Unknown && part.Info.Partial && old.Mark==e.Mark && old.Config==e.Config))){
                var previous=old.Copy();previous.Stale=true;rows[e.Id]=previous;if(!old.Stale)saved.Add(previous);continue;
            }
            var diff=Compare(old,e,at,reason);
            if(diff!=null&&!baseline&&(!e.Dormant||(old!=null&&!old.Dormant)))changes.Add(diff);
            if(diff!=null || old==null || old.Stale!=e.Stale || old.State!=e.State || old.Status!=e.Status || old.Version!=e.Version || old.Product!=e.Product || old.Company!=e.Company || old.Detail!=e.Detail || old.Origin!=e.Origin || !TaskFacts.Same(old.TaskRules,e.TaskRules))saved.Add(e);
            rows[e.Id]=e;
        }
        var missing=rows.Values.Where(i=>i.Source==part.Info.Source && !part.Items.ContainsKey(i.Id)).ToList();
        foreach(var old in missing){
            if(part.KeepAll||part.Protected.Contains(old.Id)){
                if(!old.Stale){var pending=old.Copy();pending.Stale=true;rows[old.Id]=pending;saved.Add(pending);}
            }else{
                rows.Remove(old.Id);removed.Add(old.Id);
                if(!baseline&&!old.Dormant)changes.Add(Compare(old,null,at,reason));
            }
        }
        part.Info.Count=part.Items.Values.Count(e=>!e.Dormant);
        return changes;
    }
}
internal sealed class Archive:IDisposable{
    const string lib="winsqlite3.dll";
    [DllImport(lib,CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_open16([MarshalAs(UnmanagedType.LPWStr)]string path,out IntPtr db);
    [DllImport(lib,CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_close_v2(IntPtr db);
    [DllImport(lib,CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_busy_timeout(IntPtr db,int ms);
    [DllImport(lib,CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_prepare16_v2(IntPtr db,[MarshalAs(UnmanagedType.LPWStr)]string sql,int n,out IntPtr stmt,IntPtr tail);
    [DllImport(lib,CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_step(IntPtr s);
    [DllImport(lib,CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_finalize(IntPtr s);
    [DllImport(lib,CallingConvention=CallingConvention.Cdecl)] static extern IntPtr sqlite3_column_text16(IntPtr s,int i);
    [DllImport(lib,CallingConvention=CallingConvention.Cdecl)] static extern long sqlite3_last_insert_rowid(IntPtr db);
    [DllImport(lib,CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_bind_text16(IntPtr s,int i,[MarshalAs(UnmanagedType.LPWStr)]string value,int n,IntPtr free);
    IntPtr db;
    readonly JavaScriptSerializer json=new JavaScriptSerializer{MaxJsonLength=8000000};
    static readonly byte[] salt=Encoding.UTF8.GetBytes("StartupGuard/1/user-snapshots");
    public static string FileFor(string folder){
        string tag;using(var user=WindowsIdentity.GetCurrent())tag=Util.Hash(user.User.Value).Substring(0,10).Replace("/","_").Replace("+","-");
        return Path.Combine(folder,"history-"+tag+".sqlite3");
    }
    public Archive(string folder){
        Directory.CreateDirectory(folder);
        try{
            Check(sqlite3_open16(FileFor(folder),out db)); Check(sqlite3_busy_timeout(db,3000));
            Exec("PRAGMA trusted_schema=OFF");Exec("PRAGMA temp_store=MEMORY");Exec("PRAGMA journal_mode=DELETE");
            Exec("CREATE TABLE IF NOT EXISTS inventory (id TEXT PRIMARY KEY, payload TEXT NOT NULL)");
            Exec("CREATE TABLE IF NOT EXISTS changes (seq INTEGER PRIMARY KEY AUTOINCREMENT, payload TEXT NOT NULL)");
            Exec("CREATE TABLE IF NOT EXISTS meta (id TEXT PRIMARY KEY, value TEXT NOT NULL)");
        }catch{Dispose();throw;}
    }
    public void Dispose(){if(db!=IntPtr.Zero){sqlite3_close_v2(db);db=IntPtr.Zero;}}
    string Encode(object record){return Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(json.Serialize(record)),salt,DataProtectionScope.CurrentUser));}
    T Decode<T>(string data){return json.Deserialize<T>(Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(data),salt,DataProtectionScope.CurrentUser)));}
    void Check(int rc){if(rc!=0)throw new IOException("SQLite "+rc);}
    void Query(string sql,Action<IntPtr> read,params string[] args){
        IntPtr s=IntPtr.Zero;
        try{Check(sqlite3_prepare16_v2(db,sql,-1,out s,IntPtr.Zero));
            for(int i=0;i<args.Length;i++)Check(sqlite3_bind_text16(s,i+1,args[i],-1,new IntPtr(-1)));
            int rc;while((rc=sqlite3_step(s))==100){if(read!=null)read(s);}if(rc!=101)Check(rc);
        }finally{if(s!=IntPtr.Zero)sqlite3_finalize(s);}
    }
    void Exec(string sql,params string[] args){Query(sql,null,args);}
    static string Get(IntPtr s,int i){return Marshal.PtrToStringUni(sqlite3_column_text16(s,i));}
    public HashSet<string> Load(Dictionary<string,Entry> entries, List<Change> history){
        var set=new HashSet<string>();Query("SELECT id FROM meta WHERE value='seen'",s=>set.Add(Get(s,0)));
        Query("SELECT payload FROM inventory",s=>{var row=Decode<Entry>(Get(s,0));entries.Add(row.Id,row);});
        Query("SELECT seq,payload FROM changes ORDER BY seq DESC LIMIT 3000",s=>{var c=Decode<Change>(Get(s,1));c.Seq=Int64.Parse(Get(s,0));history.Add(c);});
        return set;
    }
    public void Save(List<Entry> add,List<string> remove,List<Change> changes,IEnumerable<string> sets){
        var marks=sets.ToList();
        if(add.Count+remove.Count+changes.Count+marks.Count==0)return;
        Exec("BEGIN IMMEDIATE");
        try{
            foreach(var id in remove)Exec("DELETE FROM inventory WHERE id=?",id);
            foreach(var e in add)Exec("INSERT OR REPLACE INTO inventory (id,payload) VALUES(?,?)",e.Id,Encode(e));
            foreach(var c in changes){Exec("INSERT INTO changes(payload) VALUES (?)",Encode(c));c.Seq=sqlite3_last_insert_rowid(db);}
            foreach(var source in marks)Exec("INSERT OR IGNORE INTO meta (id,value) VALUES(?,'seen')",source);
            if(changes.Count>0)Exec("DELETE FROM changes WHERE seq <= (SELECT MAX(seq)-3000 FROM changes)");
            Exec("COMMIT");
        }catch{try{Exec("ROLLBACK");}catch{}throw;}
    }
}
}
