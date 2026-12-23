using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Map = System.Collections.Generic.Dictionary<string, object>;

namespace PagatiDive {
internal sealed class PlanItem {
    internal string Text = "";
    internal bool Done;
}
internal sealed class SessionMemory {
    const int MaxFacts = 40;
    const int MaxFactChars = 280;
    const int MaxFolders = 15;
    const int MaxObservedFiles = 160;
    const int MaxPlanChars = 600;
    const int MaxPlanSteps = 20;
    const int MaxPlanStepChars = 200;
    const int MaxTurns = 16;
    const int MaxTurnSideChars = 900;
    const int MaxListEntries = 120;
    const int MaxReadBytes = 16384;

    static readonly Guid FolderIdDownloads = new Guid("374DE290-123F-4565-9164-39C4925E467B");
    static readonly HashSet<string> SafeTextExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase){
        ".txt", ".md", ".csv", ".tsv", ".json", ".log", ".xml", ".ini", ".yaml", ".yml"
    };
    static readonly HashSet<string> SensitiveExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase){
        ".key", ".pem", ".pfx", ".p12", ".kdbx", ".ppk", ".jks", ".keystore"
    };
    static readonly HashSet<string> SensitiveDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase){
        ".ssh", ".gnupg", ".aws", ".azure", ".kube"
    };

    [DllImport("shell32.dll")]
    static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid rfid, uint dwFlags, IntPtr hToken, out IntPtr ppszPath);

    readonly object gate = new object();

    internal readonly List<string> Facts = new List<string>();
    internal readonly List<string> ObservedFiles = new List<string>();
    internal readonly List<string> VisitedFolders = new List<string>();
    internal readonly List<string> Turns = new List<string>();
    internal readonly List<PlanItem> PlanSteps = new List<PlanItem>();
    internal string ActivePlan = "";
    internal bool Persist = true;
    internal string FilePathOverride { get; set; }

    string MemoryPath {
        get {
            if (!String.IsNullOrEmpty(FilePathOverride)) return FilePathOverride;
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PagatiDive");
            return Path.Combine(dir, "memory.json");
        }
    }

    static string CapText(string s, int max) {
        if (String.IsNullOrEmpty(s) || s.Length <= max) return s ?? "";
        int cut = max;
        int space = s.LastIndexOfAny(new[] { ' ', '\n', '\r', '\t' }, Math.Min(max, s.Length - 1));
        if (space >= max * 3 / 4) cut = space;
        return s.Substring(0, cut).TrimEnd() + "...";
    }

    static string SingleLine(string s) {
        if (String.IsNullOrEmpty(s)) return "";
        return Regex.Replace(s.Trim(), @"\s+", " ");
    }

    internal static string Redact(string s) {
        if (String.IsNullOrEmpty(s)) return "";
        string r = Regex.Replace(s, @"sk-[\w.-]{8,}", "[key]");
        r = Regex.Replace(r, @"AIza[\w-]{20,}", "[key]");
        r = Regex.Replace(r, @"ghp_[\w]{20,}", "[key]");
        r = Regex.Replace(r, @"xox[bp]-[\w-]{10,}", "[key]");
        r = Regex.Replace(r, @"(?i)\bBearer\s+\S{12,}", "Bearer [key]");
        return r;
    }

    static void AddUniqueCapped(List<string> list, string value, int maxItems) {
        if (String.IsNullOrEmpty(value)) return;
        for (int i = list.Count - 1; i >= 0; i--) {
            if (String.Equals(list[i], value, StringComparison.OrdinalIgnoreCase)) {
                list.RemoveAt(i);
            }
        }
        list.Add(value);
        while (list.Count > maxItems) list.RemoveAt(0);
    }

    internal void AddFact(string fact) {
        if (String.IsNullOrWhiteSpace(fact)) return;
        string clean = CapText(SingleLine(Redact(fact)), MaxFactChars);
        if (clean.Length == 0) return;
        lock (gate) {
            AddUniqueCapped(Facts, clean, MaxFacts);
        }
    }

    internal void RecordFolder(string folder, IEnumerable<string> files) {
        if (String.IsNullOrWhiteSpace(folder)) return;
        string cleanFolder = SingleLine(Redact(folder)).TrimEnd('\\', '/');
        if (cleanFolder.Length == 0) return;
        lock (gate) {
            AddUniqueCapped(VisitedFolders, cleanFolder, MaxFolders);
            if (files == null) return;
            foreach (string raw in files) {
                if (String.IsNullOrWhiteSpace(raw)) continue;
                string item = SingleLine(Redact(raw));
                if (item.Length == 0) continue;
                bool isDir = false;
                if (item.StartsWith("[DIR] ", StringComparison.OrdinalIgnoreCase)) {
                    isDir = true;
                    item = item.Substring(6).Trim();
                }
                string full;
                if (Path.IsPathRooted(item)) {
                    full = item;
                } else {
                    full = cleanFolder + "\\" + item.TrimStart('\\', '/');
                }
                if (isDir && !full.EndsWith("[DIR]", StringComparison.OrdinalIgnoreCase)) {
                    full += " [DIR]";
                }
                AddUniqueCapped(ObservedFiles, CapText(full, 300), MaxObservedFiles);
            }
        }
    }

    internal void SetPlan(string plan) {
        string clean = String.IsNullOrWhiteSpace(plan) ? "" : CapText(Redact(plan.Trim()), MaxPlanChars);
        lock (gate) {
            ActivePlan = clean;
        }
    }

    string PlanProgressTextLocked() {
        int total = PlanSteps.Count;
        if (total == 0) return "";
        int done = 0;
        string firstPending = "";
        for (int i = 0; i < total; i++) {
            if (PlanSteps[i].Done) done++;
            else if (firstPending.Length == 0) firstPending = PlanSteps[i].Text;
        }
        if (done >= total) return "Done " + total + "/" + total;
        return "Step " + (done + 1) + "/" + total + " · " + CapText(firstPending, 64);
    }

    internal void SetChecklist(IEnumerable<string> steps) {
        lock (gate) {
            PlanSteps.Clear();
            if (steps == null) return;
            foreach (string raw in steps) {
                if (String.IsNullOrWhiteSpace(raw)) continue;
                string clean = CapText(SingleLine(Redact(raw)), MaxPlanStepChars);
                if (clean.Length == 0) continue;
                bool dup = false;
                for (int i = 0; i < PlanSteps.Count; i++) {
                    if (String.Equals(PlanSteps[i].Text, clean, StringComparison.OrdinalIgnoreCase)) { dup = true; break; }
                }
                if (!dup) PlanSteps.Add(new PlanItem { Text = clean, Done = false });
                if (PlanSteps.Count >= MaxPlanSteps) break;
            }
            if (PlanSteps.Count > 0 && String.IsNullOrEmpty(ActivePlan)) {
                ActivePlan = CapText(PlanProgressTextLocked(), MaxPlanChars);
            }
        }
    }

    internal bool MarkPlanStepDone(int index) {
        lock (gate) {
            if (index < 0 || index >= PlanSteps.Count) return false;
            if (PlanSteps[index].Done) return false;
            PlanSteps[index].Done = true;
            return true;
        }
    }

    internal bool MarkPlanStepDone(string matchSubstring) {
        if (String.IsNullOrWhiteSpace(matchSubstring)) return false;
        string needle = matchSubstring.Trim();
        lock (gate) {
            for (int i = 0; i < PlanSteps.Count; i++) {
                if (PlanSteps[i].Done) continue;
                if (PlanSteps[i].Text.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0) {
                    PlanSteps[i].Done = true;
                    return true;
                }
            }
            return false;
        }
    }

    internal List<string> PendingPlanSteps() {
        var result = new List<string>();
        lock (gate) {
            for (int i = 0; i < PlanSteps.Count; i++) {
                if (!PlanSteps[i].Done) result.Add(PlanSteps[i].Text);
            }
        }
        return result;
    }

    internal List<PlanItem> GetPlanSteps() {
        var result = new List<PlanItem>();
        lock (gate) {
            for (int i = 0; i < PlanSteps.Count; i++) {
                result.Add(new PlanItem { Text = PlanSteps[i].Text, Done = PlanSteps[i].Done });
            }
        }
        return result;
    }

    internal bool HasPendingPlanSteps {
        get {
            lock (gate) {
                for (int i = 0; i < PlanSteps.Count; i++) {
                    if (!PlanSteps[i].Done) return true;
                }
                return false;
            }
        }
    }

    internal int PlanStepCount {
        get { lock (gate) return PlanSteps.Count; }
    }

    internal void ClearPlan() {
        lock (gate) {
            ActivePlan = "";
            PlanSteps.Clear();
        }
    }

    internal string PlanProgressText() {
        lock (gate) {
            return PlanProgressTextLocked();
        }
    }

    internal void ReplaceFacts(IEnumerable<string> lines) {
        lock (gate) {
            Facts.Clear();
            if (lines == null) return;
            foreach (string raw in lines) {
                string clean = CapText(Redact((raw ?? "").Trim()), MaxFactChars);
                if (clean.Length == 0) continue;
                bool dup = false;
                for (int i = 0; i < Facts.Count; i++) {
                    if (String.Equals(Facts[i], clean, StringComparison.OrdinalIgnoreCase)) { dup = true; break; }
                }
                if (!dup) Facts.Add(clean);
            }
            while (Facts.Count > MaxFacts) Facts.RemoveAt(0);
        }
    }

    internal void AddTurn(string userGoal, string outcome) {
        string g = CapText(Redact((userGoal ?? "").Trim()), MaxTurnSideChars);
        string o = CapText(Redact((outcome ?? "").Trim()), MaxTurnSideChars);
        if (g.Length == 0 && o.Length == 0) return;
        string entry;
        if (g.Length > 0 && o.Length > 0) entry = "Request: " + g + "\nOutcome: " + o;
        else if (g.Length > 0) entry = "Request: " + g;
        else entry = "Outcome: " + o;
        lock (gate) {
            Turns.Add(entry);
            while (Turns.Count > MaxTurns) Turns.RemoveAt(0);
        }
    }

    internal void Clear() {
        lock (gate) {
            Facts.Clear();
            ObservedFiles.Clear();
            VisitedFolders.Clear();
            Turns.Clear();
            PlanSteps.Clear();
            ActivePlan = "";
        }
    }

    static string JoinNewestWithin(List<string> items, string prefix, int budget) {
        if (items == null || items.Count == 0 || budget <= 0) return "";
        var picked = new List<string>();
        int used = 0;
        for (int i = items.Count - 1; i >= 0; i--) {
            string line = prefix + items[i];
            int extra = line.Length + (picked.Count > 0 ? 1 : 0);
            if (used + extra > budget) {
                if (picked.Count == 0) {
                    string clipped = CapText(line, budget);
                    if (clipped.Length > 0) picked.Add(clipped);
                }
                break;
            }
            picked.Add(line);
            used += extra;
        }
        picked.Reverse();
        return String.Join("\n", picked.ToArray());
    }

    internal string ToPromptText(int maxChars = 6000) {
        if (maxChars <= 0) return "";
        string plan;
        List<string> facts, folders, files, turns;
        List<PlanItem> steps;
        lock (gate) {
            plan = ActivePlan ?? "";
            facts = new List<string>(Facts);
            folders = new List<string>(VisitedFolders);
            files = new List<string>(ObservedFiles);
            turns = new List<string>(Turns);
            steps = new List<PlanItem>();
            for (int i = 0; i < PlanSteps.Count; i++) {
                steps.Add(new PlanItem { Text = PlanSteps[i].Text, Done = PlanSteps[i].Done });
            }
        }
        if (plan.Length == 0 && steps.Count == 0 && facts.Count == 0 && folders.Count == 0 && files.Count == 0 && turns.Count == 0) {
            return "";
        }

        var sections = new List<string>();
        int remaining = maxChars;

        if ((plan.Length > 0 || steps.Count > 0) && remaining > 40) {
            string header = "Active plan:\n";
            var planLines = new List<string>();
            if (steps.Count > 0) {
                for (int i = 0; i < steps.Count; i++) {
                    planLines.Add((steps[i].Done ? "- [x] " : "- [ ] ") + steps[i].Text);
                }
            }
            if (plan.Length > 0) {
                if (steps.Count == 0 || !plan.StartsWith("Step ", StringComparison.Ordinal)) {
                    planLines.Add(plan);
                }
            }
            string combinedPlan = String.Join("\n", planLines.ToArray());
            int bodyBudget = Math.Min(combinedPlan.Length, Math.Max(0, remaining - header.Length - 2));
            string block = header + CapText(combinedPlan, bodyBudget);
            sections.Add(block);
            remaining -= block.Length + 2;
        }

        if (facts.Count > 0 && remaining > 40) {
            string header = "Known facts:\n";
            int factBudget = Math.Min(remaining - header.Length, maxChars / 3);
            if (factBudget < 120) factBudget = remaining - header.Length;
            string body = JoinNewestWithin(facts, "- ", factBudget);
            if (body.Length > 0) {
                string block = header + body;
                sections.Add(block);
                remaining -= block.Length + 2;
            }
        }

        if ((folders.Count > 0 || files.Count > 0) && remaining > 60) {
            string header = "Visited folders & files seen:\n";
            int secBudget = Math.Min(remaining - header.Length, maxChars * 2 / 5);
            if (secBudget < 180) secBudget = remaining - header.Length;
            var parts = new List<string>();
            if (folders.Count > 0) {
                int fBudget = Math.Min(secBudget / 3 + 80, secBudget);
                string fBody = JoinNewestWithin(folders, "- ", fBudget);
                if (fBody.Length > 0) {
                    string fBlock = "Folders:\n" + fBody;
                    parts.Add(fBlock);
                    secBudget -= fBlock.Length + 1;
                }
            }
            if (files.Count > 0 && secBudget > 30) {
                string fileHeader = "Files:\n";
                var recentFiles = files.Count > 10 ? files.GetRange(files.Count - 10, 10) : files;
                string fileBody = JoinNewestWithin(recentFiles, "- ", secBudget - fileHeader.Length);
                if (fileBody.Length > 0) parts.Add(fileHeader + fileBody);
            }
            if (parts.Count > 0) {
                string block = header + String.Join("\n", parts.ToArray());
                sections.Add(block);
                remaining -= block.Length + 2;
            }
        }

        if (turns.Count > 0 && remaining > 40) {
            string header = "Recent conversation:\n";
            string body = JoinNewestWithin(turns, "", remaining - header.Length);
            if (body.Length > 0) {
                sections.Add(header + body);
            }
        }

        string result = String.Join("\n\n", sections.ToArray());
        if (result.Length > maxChars) result = CapText(result, maxChars);
        return result;
    }

    internal void Save() {
        if (!Persist) return;
        string tmp = null;
        try {
            Map snapshot;
            lock (gate) {
                var serializedSteps = new List<Map>();
                for (int i = 0; i < PlanSteps.Count; i++) {
                    serializedSteps.Add(new Map {
                        { "text", PlanSteps[i].Text },
                        { "done", PlanSteps[i].Done }
                    });
                }
                snapshot = new Map {
                    { "version", 2 },
                    { "activePlan", ActivePlan ?? "" },
                    { "planSteps", serializedSteps },
                    { "facts", new List<string>(Facts) },
                    { "visitedFolders", new List<string>(VisitedFolders) },
                    { "observedFiles", new List<string>(ObservedFiles) },
                    { "turns", new List<string>(Turns) }
                };
            }
            string path = MemoryPath;
            string dir = Path.GetDirectoryName(path);
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            tmp = Path.Combine(dir, "memory.json.tmp." + Guid.NewGuid().ToString("N"));
            var json = new JavaScriptSerializer { MaxJsonLength = 2000000, RecursionLimit = 20 };
            File.WriteAllText(tmp, json.Serialize(snapshot), Encoding.UTF8);
            if (File.Exists(path)) {
                try { File.Replace(tmp, path, null, true); tmp = null; }
                catch (PlatformNotSupportedException) { File.Delete(path); File.Move(tmp, path); tmp = null; }
                catch (IOException) { File.Delete(path); File.Move(tmp, path); tmp = null; }
            } else {
                File.Move(tmp, path);
                tmp = null;
            }
        } catch (Exception) {
        } finally {
            if (tmp != null) {
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch (Exception) { }
            }
        }
    }

    static List<string> ReadStringList(Map d, string key) {
        var result = new List<string>();
        object v;
        if (d == null || !d.TryGetValue(key, out v) || v == null || v is string) return result;
        var list = v as System.Collections.IEnumerable;
        if (list == null) return result;
        foreach (object item in list) {
            string s = item as string;
            if (!String.IsNullOrWhiteSpace(s)) result.Add(s);
        }
        return result;
    }

    internal void Load() {
        if (!Persist) return;
        try {
            string path = MemoryPath;
            if (!File.Exists(path)) return;
            var json = new JavaScriptSerializer { MaxJsonLength = 2000000, RecursionLimit = 20 };
            var d = json.Deserialize<Map>(File.ReadAllText(path, Encoding.UTF8));
            if (d == null) return;
            object planObj;
            string plan = d.TryGetValue("activePlan", out planObj) && planObj is string ? (string)planObj : "";
            var facts = ReadStringList(d, "facts");
            var folders = ReadStringList(d, "visitedFolders");
            var files = ReadStringList(d, "observedFiles");
            var turns = ReadStringList(d, "turns");
            var loadedSteps = new List<PlanItem>();
            object stepsObj;
            if (d.TryGetValue("planSteps", out stepsObj) && stepsObj != null && !(stepsObj is string)) {
                var seq = stepsObj as System.Collections.IEnumerable;
                if (seq != null) {
                    foreach (object raw in seq) {
                        var m = raw as Map;
                        if (m == null) continue;
                        object tObj, doneObj;
                        string t = m.TryGetValue("text", out tObj) && tObj is string ? (string)tObj : "";
                        string clean = CapText(SingleLine(Redact(t)), MaxPlanStepChars);
                        if (clean.Length == 0) continue;
                        bool done = m.TryGetValue("done", out doneObj) && true.Equals(doneObj);
                        loadedSteps.Add(new PlanItem { Text = clean, Done = done });
                        if (loadedSteps.Count >= MaxPlanSteps) break;
                    }
                }
            }
            lock (gate) {
                Facts.Clear();
                VisitedFolders.Clear();
                ObservedFiles.Clear();
                Turns.Clear();
                PlanSteps.Clear();
                ActivePlan = String.IsNullOrWhiteSpace(plan) ? "" : CapText(Redact(plan.Trim()), MaxPlanChars);
                foreach (var ps in loadedSteps) PlanSteps.Add(ps);
                foreach (string f in facts) {
                    string clean = CapText(SingleLine(Redact(f)), MaxFactChars);
                    if (clean.Length > 0) AddUniqueCapped(Facts, clean, MaxFacts);
                }
                foreach (string fol in folders) {
                    string clean = SingleLine(Redact(fol)).TrimEnd('\\', '/');
                    if (clean.Length > 0) AddUniqueCapped(VisitedFolders, clean, MaxFolders);
                }
                foreach (string fi in files) {
                    string clean = CapText(SingleLine(Redact(fi)), 300);
                    if (clean.Length > 0) AddUniqueCapped(ObservedFiles, clean, MaxObservedFiles);
                }
                foreach (string t in turns) {
                    string clean = CapText(Redact(t.Trim()), MaxTurnSideChars * 2 + 32);
                    if (clean.Length > 0) {
                        Turns.Add(clean);
                        while (Turns.Count > MaxTurns) Turns.RemoveAt(0);
                    }
                }
            }
        } catch (Exception) { }
    }

    static string GetDownloadsFolder(string userProfile) {
        IntPtr ptr = IntPtr.Zero;
        try {
            if (SHGetKnownFolderPath(FolderIdDownloads, 0, IntPtr.Zero, out ptr) == 0 && ptr != IntPtr.Zero) {
                string path = Marshal.PtrToStringUni(ptr);
                if (!String.IsNullOrWhiteSpace(path)) return path;
            }
        } catch (Exception) {
        } finally {
            if (ptr != IntPtr.Zero) Marshal.FreeCoTaskMem(ptr);
        }
        return String.IsNullOrEmpty(userProfile) ? "" : Path.Combine(userProfile, "Downloads");
    }

    static string SafeFolder(Environment.SpecialFolder folder, string fallbackName, string userProfile) {
        try {
            string p = Environment.GetFolderPath(folder);
            if (!String.IsNullOrWhiteSpace(p)) return p;
        } catch (Exception) { }
        return String.IsNullOrEmpty(userProfile) || String.IsNullOrEmpty(fallbackName) ? "" : Path.Combine(userProfile, fallbackName);
    }

    static string SafeFullPath(string p) {
        try { return Path.GetFullPath(p); }
        catch (ArgumentException) { return ""; }
        catch (NotSupportedException) { return ""; }
        catch (PathTooLongException) { return ""; }
    }

    internal static string ResolveKnownPath(string pathOrAlias) {
        if (String.IsNullOrWhiteSpace(pathOrAlias)) return "";
        string p = pathOrAlias.Trim().Trim('"').Trim();
        if (p.Length == 0 || p.IndexOf('\0') >= 0) return "";
        try {
            if (p.IndexOfAny(Path.GetInvalidPathChars()) >= 0) return "";
        } catch (Exception) { return ""; }

        string user = "";
        try { user = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile); } catch (Exception) { }
        string desktop = SafeFolder(Environment.SpecialFolder.DesktopDirectory, "Desktop", user);
        if (desktop == "") desktop = SafeFolder(Environment.SpecialFolder.Desktop, "Desktop", user);
        string downloads = GetDownloadsFolder(user);
        string documents = SafeFolder(Environment.SpecialFolder.MyDocuments, "Documents", user);
        string pictures = SafeFolder(Environment.SpecialFolder.MyPictures, "Pictures", user);
        string music = SafeFolder(Environment.SpecialFolder.MyMusic, "Music", user);
        string videos = SafeFolder(Environment.SpecialFolder.MyVideos, "Videos", user);

        if (!String.IsNullOrEmpty(user)) {
            p = Regex.Replace(p, @"(?i)%USERPROFILE%", user.Replace("$", "$$"));
            if (p == "~") return SafeFullPath(user);
            if (p.StartsWith(@"~\") || p.StartsWith("~/")) {
                p = Path.Combine(user, p.Substring(2).Replace('/', '\\'));
            }
        }

        string norm = p.Replace('/', '\\');
        string trimmed = norm.TrimEnd('\\');
        string lower = trimmed.ToLowerInvariant();

        var aliases = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) {
            { "desktop", desktop },
            { "downloads", downloads },
            { "documents", documents },
            { "my documents", documents },
            { "pictures", pictures },
            { "my pictures", pictures },
            { "music", music },
            { "my music", music },
            { "videos", videos },
            { "my videos", videos },
            { "home", user },
            { "userprofile", user }
        };

        string mapped;
        if (aliases.TryGetValue(lower, out mapped)) {
            return String.IsNullOrEmpty(mapped) ? "" : SafeFullPath(mapped);
        }

        foreach (var kv in aliases) {
            if (String.IsNullOrEmpty(kv.Value)) continue;
            string prefix = kv.Key + "\\";
            if (lower.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) {
                string rest = trimmed.Substring(prefix.Length);
                if (rest.IndexOf(':') >= 0) return "";
                string rootFull = SafeFullPath(kv.Value);
                string resolved = SafeFullPath(Path.Combine(rootFull, rest));
                if (String.IsNullOrEmpty(rootFull) || String.IsNullOrEmpty(resolved)) return "";
                string rootPrefix = rootFull.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                if (!resolved.Equals(rootFull, StringComparison.OrdinalIgnoreCase) && !resolved.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase)) return "";
                return resolved;
            }
        }

        if (Path.IsPathRooted(norm)) {
            if (norm.StartsWith(@"\\")) return "";
            return SafeFullPath(norm);
        }

        if (norm.IndexOf(':') >= 0) return "";
        foreach (string baseDir in new[] { desktop, downloads, documents, user }) {
            if (String.IsNullOrEmpty(baseDir)) continue;
            string candidate = SafeFullPath(Path.Combine(baseDir, norm));
            if (candidate.Length > 0 && (Directory.Exists(candidate) || File.Exists(candidate))) {
                return candidate;
            }
        }
        return "";
    }

    static bool IsSensitiveName(string name) {
        if (String.IsNullOrEmpty(name)) return false;
        string lower = name.ToLowerInvariant();
        if (lower == ".env" || lower.StartsWith(".env.")) return true;
        if (SensitiveDirs.Contains(lower)) return true;
        if (lower == ".git-credentials" || lower == ".netrc" || lower == ".npmrc" || lower == ".pypirc") return true;
        if (lower.StartsWith("id_rsa") || lower.StartsWith("id_ed25519") || lower.StartsWith("id_ecdsa") || lower.StartsWith("id_dsa")) return true;
        if (lower.StartsWith("credentials") || lower.StartsWith("secret") || lower.StartsWith("secrets") || lower.StartsWith("passwords") || lower == "wallet.dat") return true;
        string ext = "";
        try { ext = Path.GetExtension(lower); } catch (Exception) { }
        if (SensitiveExtensions.Contains(ext)) return true;
        return false;
    }

    static bool IsSensitivePath(string fullPath) {
        if (String.IsNullOrEmpty(fullPath)) return false;
        string[] parts = fullPath.Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < parts.Length; i++) {
            string seg = parts[i].ToLowerInvariant();
            if (SensitiveDirs.Contains(seg)) return true;
        }
        string name = "";
        try { name = Path.GetFileName(fullPath); } catch (Exception) { }
        return IsSensitiveName(name);
    }

    static bool IsHiddenOrSystem(FileSystemInfo info) {
        try {
            FileAttributes attr = info.Attributes;
            return (attr & FileAttributes.Hidden) != 0 || (attr & FileAttributes.System) != 0;
        } catch (Exception) { return true; }
    }

    static string FormatSize(long bytes) {
        if (bytes < 1024) return bytes + " B";
        if (bytes < 1024 * 1024) return (bytes / 1024.0).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + " KB";
        return (bytes / (1024.0 * 1024.0)).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + " MB";
    }

    internal static string ListFolderSafe(string pathOrAlias, out string resolvedFolder, out List<string> files) {
        resolvedFolder = "";
        files = new List<string>();
        string path = ResolveKnownPath(pathOrAlias);
        if (String.IsNullOrEmpty(path) || !Directory.Exists(path)) {
            return "Folder not found or unavailable.";
        }
        if (IsSensitivePath(path)) {
            return "Refused to list a protected credential directory.";
        }
        resolvedFolder = path;
        bool truncated = false;
        try {
            var dirInfo = new DirectoryInfo(path);
            var entries = new List<FileSystemInfo>();
            foreach (FileSystemInfo item in dirInfo.EnumerateFileSystemInfos()) {
                if (IsHiddenOrSystem(item) || IsSensitiveName(item.Name)) continue;
                entries.Add(item);
                if (entries.Count >= MaxListEntries * 2) { truncated = true; break; }
            }
            entries.Sort(delegate(FileSystemInfo a, FileSystemInfo b) {
                bool ad = (a.Attributes & FileAttributes.Directory) != 0;
                bool bd = (b.Attributes & FileAttributes.Directory) != 0;
                if (ad != bd) return ad ? -1 : 1;
                return StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name);
            });
            if (entries.Count > MaxListEntries) {
                truncated = true;
                entries.RemoveRange(MaxListEntries, entries.Count - MaxListEntries);
            }
            foreach (FileSystemInfo item in entries) {
                bool isDir = false;
                try { isDir = (item.Attributes & FileAttributes.Directory) != 0; } catch (Exception) { continue; }
                if (isDir) {
                    files.Add("[DIR] " + item.Name);
                } else {
                    long len = 0;
                    try { len = ((FileInfo)item).Length; } catch (Exception) { }
                    files.Add(item.Name + " (" + FormatSize(len) + ")");
                }
            }
        } catch (UnauthorizedAccessException) {
            return "Access denied for folder: " + path;
        } catch (IOException e) {
            return "Could not read folder: " + Redact(e.Message);
        }

        if (files.Count == 0) return "Folder: " + resolvedFolder + "\n(empty folder)";
        string listing = "Folder: " + resolvedFolder + "\n" + String.Join("\n", files.ToArray());
        if (truncated) listing += "\n(showing first " + MaxListEntries + " entries)";
        return listing;
    }

    internal static string ReadTextSafe(string pathOrAlias) {
        string path = ResolveKnownPath(pathOrAlias);
        if (String.IsNullOrEmpty(path) || !File.Exists(path)) {
            return "File not found or unavailable.";
        }
        if (IsSensitivePath(path)) {
            return "Refused to read a protected or credential file.";
        }
        string ext = "";
        try { ext = Path.GetExtension(path); } catch (Exception) { }
        bool isRich = DocsOcr.SupportsFile(path);
        if (!SafeTextExtensions.Contains(ext) && !isRich) {
            return "Unsupported file type (" + (ext == "" ? "no extension" : ext) + "). Open this file visually to inspect it.";
        }
        try {
            var info = new FileInfo(path);
            if ((info.Attributes & FileAttributes.Hidden) != 0 || (info.Attributes & FileAttributes.System) != 0) {
                return "Refused to read a hidden or system file.";
            }
            if (isRich && !SafeTextExtensions.Contains(ext)) {
                try {
                    string extracted = DocsOcr.ReadRichFile(path, MaxReadBytes);
                    if (String.IsNullOrWhiteSpace(extracted)) {
                        return "No readable text found in " + Path.GetFileName(path) + ". Open this file visually to inspect it.";
                    }
                    return "File: " + path + "\n" + Redact(extracted);
                } catch (InvalidDataException e) {
                    return "Refused to read malformed or oversized document: " + Redact(e.Message);
                } catch (UnauthorizedAccessException) {
                    return "Access denied for file: " + path;
                } catch (Exception e) {
                    return "Could not read file: " + Redact(e.Message);
                }
            }
            byte[] buf = new byte[MaxReadBytes];
            int total = 0;
            bool truncated = info.Length > MaxReadBytes;
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) {
                while (total < buf.Length) {
                    int n = fs.Read(buf, total, buf.Length - total);
                    if (n <= 0) break;
                    total += n;
                }
                if (!truncated && fs.ReadByte() >= 0) truncated = true;
            }
            Encoding enc = Encoding.UTF8;
            int offset = 0;
            bool utf16 = false;
            if (total >= 3 && buf[0] == 0xEF && buf[1] == 0xBB && buf[2] == 0xBF) {
                offset = 3;
            } else if (total >= 2 && buf[0] == 0xFF && buf[1] == 0xFE) {
                enc = Encoding.Unicode; offset = 2; utf16 = true;
            } else if (total >= 2 && buf[0] == 0xFE && buf[1] == 0xFF) {
                enc = Encoding.BigEndianUnicode; offset = 2; utf16 = true;
            }
            if (!utf16) {
                for (int i = offset; i < total; i++) {
                    if (buf[i] == 0) return "Refused to read binary file content.";
                }
            }
            string text = Redact(enc.GetString(buf, offset, total - offset));
            if (truncated) text += "\n[truncated at 16 KB]";
            return "File: " + path + "\n" + text;
        } catch (UnauthorizedAccessException) {
            return "Access denied for file: " + path;
        } catch (IOException e) {
            return "Could not read file: " + Redact(e.Message);
        }
    }
}
}
