// Windows PowerShell 5.1 / .NET Framework. Use trusted, reviewed builds only.
// No executable entry point, Host, Engine, UsageTracker or scanner is invoked.
// Each Archive / UsageFile receives an explicit scratch path. In 1.1.0 the
// static Util.Home is fixed, but these methods and Util.Hash never use it.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;

namespace GuardMigration {
    public static class Acceptance {
        const string T0 = "2025-03-01 10:00:00", T1 = "2025-03-02 10:00:00";
        const string T2 = "2025-03-03 10:00:00", T3 = "2025-03-04 10:00:00";
        const string Source = "计划任务";
        static object Get(object instance, string name) {
            return instance.GetType().GetProperty(name).GetValue(instance, null);
        }
        static void Set(object instance, string name, object value) {
            instance.GetType().GetProperty(name).SetValue(instance, value, null);
        }
        static object Call(object target, string name, params object[] args) {
            var type = target as Type;
            return (type ?? target.GetType()).GetMethod(name).Invoke(type == null ? target : null, args);
        }
        static void Require(bool ok, string description) {
            if (!ok) throw new InvalidDataException("Check failed - " + description);
        }

        sealed class Build {
            readonly Assembly image;
            internal readonly string Label;
            internal Build(string path, string version) {
                // Loading the bytes avoids locking the binary or searching its directory for dependencies.
                byte[] bytes = File.ReadAllBytes(path);
                var name = Assembly.ReflectionOnlyLoad(bytes).GetName();
                Require(name.Name == "启动哨兵" && name.Version.ToString() == version + ".0", "binary identity " + version);
                image = Assembly.Load(bytes);
                Label = version;
            }
            internal Type T(string name) { return image.GetType("StartupGuard." + name, true); }
            internal object New(string name, params object[] args) { return Activator.CreateInstance(T(name), args); }
            internal IList ListOf(string name) {
                return (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(T(name)));
            }
            internal IDictionary Entries() {
                return (IDictionary)Activator.CreateInstance(typeof(Dictionary<,>).MakeGenericType(typeof(string), T("Entry")));
            }
            // An Exec with a literal subpath bypasses COM handlers, executable lookup and registry resolution.
            internal object Parse(string name, string arg, bool network, int delay) {
                string xml = "<Task><Triggers><LogonTrigger><Delay>PT" + delay + "M</Delay></LogonTrigger></Triggers>"
                    + "<Settings><Enabled>true</Enabled><RunOnlyIfNetworkAvailable>"
                    + (network ? "true" : "false") + "</RunOnlyIfNetworkAvailable></Settings>"
                    + @"<Actions><Exec><Command>fixtures\demo.bin</Command><Arguments>--sample "
                    + arg + "</Arguments></Exec></Actions></Task>";
                return Call(T("Sources"), "ParseTask", @"\MigrationFixture\" + name, xml);
            }
            internal string Hash(string text) { return (string)Call(T("Util"), "Hash", text); }
        }

        sealed class Store {
            internal readonly Build App;
            readonly string folder;
            readonly object usage;
            internal readonly string History, Statistics;
            internal Store(Build app, string path) {
                App = app;
                folder = path;
                History = (string)Call(app.T("Archive"), "FileFor", path);
                usage = app.New("UsageFile", path);
                Statistics = (string)usage.GetType().GetField("PathName").GetValue(usage);
                Require(Path.GetDirectoryName(History) == path && Path.GetDirectoryName(Statistics) == path,
                        "all stores use the supplied directory");
            }
            internal Snapshot Read() {
                var snap = new Snapshot { Rows = App.Entries(), Changes = App.ListOf("Change") };
                using (var db = (IDisposable)App.New("Archive", folder))
                    snap.Seen = (HashSet<string>)Call(db, "Load", snap.Rows, snap.Changes);
                return snap;
            }
            internal void Merge(bool first, string at, string arg, bool network, int expected) {
                var snap = Read();
                Require(snap.Seen.Contains(Source) != first, "baseline marker");
                var batch = App.New("Batch", 2, "fixture");
                Call(batch, "Add", App.Parse("Alpha", arg, network, 2));
                Call(batch, "Add", App.Parse("Beta", "fixed", false, 2));
                var removed = new List<string>();
                var saved = App.ListOf("Entry");
                var changes = (IList)Call(App.T("Delta"), "Merge", snap.Rows, batch, first, at, "fixture", removed, saved);
                Require(removed.Count == 0 && changes.Count == expected, "event count at " + at);
                if (at == T2) Require(saved.Count == 2, "persist new task facts without an event");
                using (var db = (IDisposable)App.New("Archive", folder))
                    Call(db, "Save", saved, removed, changes, new[] { Source });
            }
            internal void CheckRows(bool facts, bool changed) {
                var snap = Read();
                Require(snap.Seen.SetEquals(new[] { Source }) && snap.Rows.Count == 2, "source coverage and snapshot");
                var row = snap.Rows[App.Hash(@"2|\MIGRATIONFIXTURE\ALPHA")];
                var other = snap.Rows[App.Hash(@"2|\MIGRATIONFIXTURE\BETA")];
                Require(row != null && other != null && (string)Get(other, "Changed") == T0, "unchanged control task");
                Require((string)Get(row, "First") == T0 && (string)Get(row, "Changed") == (changed ? T3 : T1)
                        && ((string)Get(row, "Command")).EndsWith("--sample revised"), "identity, command and times");
                Require(snap.Changes.Count == (changed ? 2 : 1), "history length");
                object original = snap.Changes[snap.Changes.Count - 1];
                Require((long)Get(original, "Seq") == 1 && (string)Get(original, "At") == T1
                        && ((string)Get(Get(original, "Before"), "Command")).EndsWith("--sample original")
                        && ((string)Get(Get(original, "After"), "Command")).EndsWith("--sample revised"),
                        "legacy event, sequence and pair");
                if (App.Label == "1.1.2") {
                    object rule = Get(row, "TaskRules");
                    Require((rule != null) == facts && (Get(other, "TaskRules") != null) == facts,
                            "facts baseline restored on reopen");
                    if (facts) {
                        var settings = (IDictionary)Get(rule, "Settings");
                        Require((string)settings["RunOnlyIfNetworkAvailable"] == (changed ? "开" : "关"),
                                "network condition persisted");
                    } else {
                        var newTrigger = App.Parse("Alpha", "revised", false, 3);
                        var diff = Call(App.T("Delta"), "Compare", row, newTrigger, T2, "fixture");
                        Require(diff != null && ((string)Get(diff, "Fields")).Contains("触发条件"),
                                "real trigger change on first comparison");
                    }
                }
                if (changed) {
                    object latest = snap.Changes[0];
                    Require((long)Get(latest, "Seq") == 2 && (string)Get(latest, "At") == T3 &&
                            ((string)Get(latest, "Fields")).Contains("仅联网时运行由关改为开"),
                            "single network condition event");
                }
            }
            internal void WriteStats(bool enabled, bool update) {
                object data = update ? Call(usage, "Read") : App.New("UsageData");
                Set(data, "Enabled", enabled);
                Set(data, "Days", enabled ? 30 : 7);
                Set(data, "Sort", enabled ? 1 : 2);
                var daily = (Dictionary<string, Dictionary<string, int>>)Get(data, "Daily");
                string key = App.Hash("group:fixture");
                if (!update) {
                    daily.Add("20250301", new Dictionary<string, int> {{key, 0}});
                    daily.Add("20250302", new Dictionary<string, int> {{key, 7}});
                } else daily["20250302"][key]++;
                Call(usage, "Write", data);
            }
            internal void CheckStats(bool enabled, int count) {
                var data = Call(usage, "Read");
                var daily = (Dictionary<string, Dictionary<string, int>>)Get(data, "Daily");
                string key = App.Hash("group:fixture");
                Require((bool)Get(data, "Enabled") == enabled && (int)Get(data, "Days") == (enabled ? 30 : 7)
                        && (int)Get(data, "Sort") == (enabled ? 1 : 2), "usage settings");
                Require(daily.Count == 2 && daily["20250301"].Count == 1 && daily["20250301"][key] == 0 &&
                        daily["20250302"].Count == 1 && daily["20250302"][key] == count, "daily counts including zero");
            }
        }
        sealed class Snapshot {
            internal IDictionary Rows;
            internal IList Changes;
            internal HashSet<string> Seen;
        }

        // Every directory is newly created. Never enumerate or remove anything in the input locations.
        static string NewFolder(string parent, string name) {
            var path = Path.Combine(parent, name);
            Require(!Directory.Exists(path) && !File.Exists(path), "fresh scratch directory");
            Directory.CreateDirectory(path);
            Require((File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0, "scratch directory is local");
            return path;
        }
        static void Scenario(Build prior, Build next, bool enabled, string root, TextWriter log) {
            string id = prior.Label + (enabled ? "-on" : "-off");
            string before = NewFolder(root, id + "-original");
            string copy = NewFolder(root, id + "-copy");
            var old = new Store(prior, before);
            var newer = new Store(next, copy);
            try {
                old.Merge(true, T0, "original", false, 0);
                old.Merge(false, T1, "revised", false, 1);
                old.WriteStats(enabled, false);
                old.CheckRows(false, false);
                old.CheckStats(enabled, 7);
                byte[] db = File.ReadAllBytes(old.History);
                byte[] stats = File.ReadAllBytes(old.Statistics);
                Require(db.Length > 0 && stats.Length > 0, "nonempty stores");
                log.WriteLine("PASS " + id + " old writer and reader, 2 tasks, 1 change, 2 daily counts");
                // Copy as an operator would, keeping legacy names rather than renaming for the new build.
                File.Copy(old.History, Path.Combine(copy, Path.GetFileName(old.History)));
                File.Copy(old.Statistics, Path.Combine(copy, Path.GetFileName(old.Statistics)));
                Require(File.Exists(newer.History) && File.Exists(newer.Statistics), "old file names still recognized");
                newer.CheckRows(false, false);
                newer.CheckStats(enabled, 7);
                newer.Merge(false, T2, "revised", false, 0);
                newer.CheckRows(true, false);
                log.WriteLine("PASS " + id + " 1.1.2 retains history and usage, recognizes changed trigger, silent baseline persisted");
                newer.Merge(false, T3, "revised", true, 1);
                newer.CheckRows(true, true);
                newer.Merge(false, "2025-03-05 10:00:00", "revised", true, 0);
                newer.CheckRows(true, true);
                newer.WriteStats(!enabled, true);
                newer.CheckStats(!enabled, 8);
                log.WriteLine("PASS " + id + " network rule change reported once across reopen, independent stats update");

                var backward = new Store(prior, copy);
                backward.CheckRows(false, true);
                backward.CheckStats(!enabled, 8);
                log.WriteLine("PASS " + id + " old reader can read the upgraded copy");
                Require(db.SequenceEqual(File.ReadAllBytes(old.History)) &&
                        stats.SequenceEqual(File.ReadAllBytes(old.Statistics)), "original unchanged during upgrade");
                var rollback = new Store(prior, before);
                rollback.CheckRows(false, false);
                rollback.CheckStats(enabled, 7);
                Require(db.SequenceEqual(File.ReadAllBytes(old.History)) &&
                        stats.SequenceEqual(File.ReadAllBytes(old.Statistics)), "original unchanged on rollback");
                log.WriteLine("PASS " + id + " original directory rollback, original files byte-identical");
            } finally {
                // Discard only the two generated, per-account files in each private fixture directory.
                foreach (string f in new[] { old.History, old.Statistics, newer.History, newer.Statistics })
                    if (File.Exists(f)) File.Delete(f);
                Directory.Delete(before, false);
                Directory.Delete(copy, false);
            }
        }

        public static void Run(string legacy, string previous, string candidate, string root) {
            using (var output = new FileStream(Path.Combine(root, "migration.log"), FileMode.CreateNew,
                                               FileAccess.Write, FileShare.Read))
            using (var log = new StreamWriter(output, new UTF8Encoding(false))) {
                log.AutoFlush = true;
                try {
                    var first = new Build(legacy, "1.1.0");
                    var second = new Build(previous, "1.1.1");
                    var next = new Build(candidate, "1.1.2");
                    log.WriteLine("PASS reviewed version slots 1.1.0, 1.1.1, 1.1.2");
                    foreach (var old in new[] { first, second })
                        foreach (var on in new[] { true, false }) Scenario(old, next, on, root, log);
                    log.WriteLine("PASS 4/4 isolated migration and rollback scenarios, same Windows account");
                } catch (Exception e) {
                    var cause = e.GetBaseException();
                    string detail = cause is InvalidDataException && cause.Message.StartsWith("Check failed - ")
                        ? cause.Message : cause.GetType().Name;
                    log.WriteLine("FAIL " + detail);
                    throw new InvalidOperationException(detail);
                }
            }
        }
    }
}
