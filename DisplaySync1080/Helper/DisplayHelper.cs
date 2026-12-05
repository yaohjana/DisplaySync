using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using System.Xml.Serialization;
using Microsoft.Win32;

[assembly: System.Reflection.AssemblyTitle("螢幕豆豆 · DisplaySync1080")]
[assembly: System.Reflection.AssemblyVersion("2.5.0.0")]

namespace DisplaySyncHelper {
    public class Preferences {
        public int SettingsVersion = 0;
        public bool StartAtLogin = true;
        public bool AutoSync = false;
        public bool ClassroomMode = false;
        public int ClassroomProfileVersion = 0;
        public bool ShowHelpers = true;
        public bool RemindUnsynced = true;
        public bool SmartHide = true;
        public int StartupDelaySeconds = 120;
        public int StableSeconds = 20;
        public int BuddySize = 76;
        public int BuddyCorner = 0;
        public int HideCountdownSeconds = 10;
        public int CheckIntervalSeconds = 60;
        public long RemindersPausedUntilUtcTicks = 0;
        public void Normalize() {
            StartupDelaySeconds = Math.Max(30, Math.Min(240, StartupDelaySeconds));
            StableSeconds = Math.Max(5, Math.Min(120, StableSeconds));
            BuddySize=Math.Max(48,Math.Min(128,BuddySize));
            BuddyCorner=Math.Max(0,Math.Min(3,BuddyCorner));
            HideCountdownSeconds=Math.Max(3,Math.Min(60,HideCountdownSeconds));
            CheckIntervalSeconds=Math.Max(10,Math.Min(600,CheckIntervalSeconds));
            RemindersPausedUntilUtcTicks=Math.Max(0,Math.Min(DateTime.MaxValue.Ticks,RemindersPausedUntilUtcTicks));
        }
        public Preferences Copy() { return (Preferences)MemberwiseClone(); }
        public bool UpgradeStartupDefaults() {
            if(SettingsVersion >= 1) return false;
            // Earlier versions persisted the temporary Hide action and did not enable login startup.
            StartAtLogin=true; ShowHelpers=true; SettingsVersion=1; return true;
        }
    }
    internal static class PausePolicy {
        public static bool Active(Preferences p, DateTime utcNow) { return p.RemindersPausedUntilUtcTicks>utcNow.Ticks; }
        public static void Set(Preferences p, int minutes, DateTime utcNow) { p.RemindersPausedUntilUtcTicks=minutes<=0 ? 0 : utcNow.AddMinutes(Math.Min(480,minutes)).Ticks; }
        public static string Description(Preferences p) {
            return Active(p,DateTime.UtcNow) ? "提醒暫停至 "+new DateTime(p.RemindersPausedUntilUtcTicks,DateTimeKind.Utc).ToLocalTime().ToString("MM/dd HH:mm") : "提醒目前正常運作";
        }
    }
    internal static class PollingPolicy {
        public static int Delay(Preferences p,bool hidden,bool countdown,bool autoPending,bool stabilizing,bool completionPending=false) {
            return !hidden && (countdown || completionPending || !PausePolicy.Active(p,DateTime.UtcNow) && (autoPending || stabilizing)) ? 3 : p.CheckIntervalSeconds;
        }
    }
    internal static class Placement {
        public static Rectangle BuddyBounds(Rectangle area, int logicalSize, int corner, float scale) {
            int margin=Math.Max(1,(int)(18*scale));
            int size=Math.Max(1,Math.Min((int)(logicalSize*scale),Math.Min(area.Width,area.Height)-2*margin));
            bool left=corner==1 || corner==3, top=corner>=2;
            int x=left ? area.Left+margin : area.Right-size-margin;
            int y=top ? area.Top+margin : area.Bottom-size-margin;
            return new Rectangle(Math.Max(area.Left,x),Math.Max(area.Top,y),size,size);
        }
        public static Point BubblePoint(Rectangle area, Size popup, Preferences p, float scale) {
            int margin=(int)(18*scale), gap=(int)((p.BuddySize+26)*scale);
            bool left=p.BuddyCorner==1 || p.BuddyCorner==3, top=p.BuddyCorner>=2;
            int x=left ? area.Left+margin : area.Right-popup.Width-margin;
            int y=top ? area.Top+gap : area.Bottom-popup.Height-gap;
            return new Point(Math.Max(area.Left,Math.Min(area.Right-popup.Width,x)),Math.Max(area.Top,Math.Min(area.Bottom-popup.Height,y)));
        }
    }
    internal sealed class SmartHideGate {
        public const int HideDelaySeconds=10;
        public bool Hidden { get; private set; }
        public double? GoodbyeAt { get; private set; }
        private bool pinned, explicitPin;
        public bool Pinned { get { return pinned; } }
        public bool CompletionPending { get; private set; }
        public bool SyncFailed { get; private set; }
        public bool Allowed(bool paused,bool visible,bool busy,bool dialogOpen,bool autoPending,bool fullscreen) {
            return (!paused || CompletionPending) && visible && !busy && !dialogOpen && !autoPending && !fullscreen;
        }
        private double lastObserved, singleStableSince, lastSingleSample;
        private string singleFingerprint;
        public bool Stabilizing { get; private set; }
        public static bool SingleScreen(Snapshot s) {
            return s!=null && s.Reliable && s.AvailableTargets==1 && s.ActiveTargets==1 && s.ActiveSources==1 &&
                s.Modes!=null && s.Modes.Length==1 && s.Modes[0]!=null && s.Modes[0].Width>0 && s.Modes[0].Height>0;
        }
        public static bool CanHide(Snapshot s) { return s!=null && s.MeetsTarget; }
        public static bool Synced(Snapshot s) {
            return s!=null && s.Reliable && s.AvailableTargets>=2 && s.ActiveTargets==s.AvailableTargets && s.IsClone && s.Resolution1080;
        }
        public void KeepVisible(bool explicitChoice=true) { pinned=true; explicitPin|=explicitChoice; CompletionPending=false; Hidden=false; CancelGoodbye(); }
        public void CompleteSync(bool succeeded) {
            SyncFailed=!succeeded; CancelGoodbye();
            CompletionPending=succeeded && !explicitPin;
            if(succeeded && !explicitPin) pinned=false;
        }
        public void CancelCompletion() { CompletionPending=false; CancelGoodbye(); }
        public void ResumeAutoHide() { Reset(); CompletionPending=true; }
        public void HideNow() { Reset(); Hidden=true; }
        public void CancelGoodbye() { GoodbyeAt=null; singleFingerprint=null; Stabilizing=false; }
        public void Reset() { pinned=false; explicitPin=false; Hidden=false; CancelGoodbye(); CompletionPending=false; SyncFailed=false; }
        public string Observe(Snapshot s, double now, bool enabled, bool allowed, int stableSeconds=20) {
            bool wasHidden=Hidden;
            if(!enabled) { Reset(); return wasHidden ? "show" : "idle"; }
            if(!CanHide(s)) {
                Hidden=false; CancelGoodbye();
                // An actual new unsynchronized episode releases the user's 'stay here' choice.
                if(s!=null && s.Reliable) { pinned=false; explicitPin=false; CompletionPending=false; }
                return wasHidden ? "show" : "idle";
            }
            lastObserved=now;
            if(!allowed || Hidden || pinned || SyncFailed) { CancelGoodbye(); return "idle"; }
            if(SingleScreen(s)) {
                string next=s.Fingerprint();
                // A single-screen sample can be a transient step while another screen connects.
                // Require continuous, unchanged samples before starting the common countdown.
                if(singleFingerprint!=next || now-lastSingleSample>10) {
                    GoodbyeAt=null; singleFingerprint=next; singleStableSince=now;
                }
                lastSingleSample=now;
                Stabilizing=now-singleStableSince<stableSeconds;
                if(Stabilizing) return "idle";
            } else if(singleFingerprint!=null) { CancelGoodbye(); }
            if(GoodbyeAt.HasValue) return "idle";
            GoodbyeAt=now; return "goodbye";
        }
        public bool Advance(double now, int delaySeconds=HideDelaySeconds) {
            if(!GoodbyeAt.HasValue || now-GoodbyeAt.Value<delaySeconds || now-lastObserved>10) return false;
            Hidden=true; GoodbyeAt=null; CompletionPending=false; return true;
        }
    }
    internal static class ManualSyncDecision {
        public static string FromSnapshot(Snapshot s) {
            if(s==null || !s.Reliable || s.ActiveTargets<1 || s.Modes==null || s.Modes.Length==0) return "unknown";
            return s.MeetsTarget ? "already" : "apply";
        }
    }
    // Reminder decisions are read-only. Only an explicit bubble action starts correction.
    internal sealed class ReminderGate {
        private readonly bool startup;
        private string fingerprint;
        private double stableSince, lastSample = -100, remindAfter;
        public bool Pending { get; private set; }
        public bool Skipped { get; private set; }
        private bool userSkipped;
        public ReminderGate(bool isStartup) { startup = isStartup; }
        public static bool Eligible(Snapshot s) {
            return s != null && s.Reliable && s.AvailableTargets >= 1 && s.ActiveTargets >= 1 &&
                s.Modes != null && s.Modes.Length > 0 && !s.MeetsTarget;
        }
        public void Invalidate(double now) { fingerprint = null; stableSince = now; Pending = false; }
        public void Skip(bool userChoice=true) { Skipped = true; userSkipped |= userChoice; Pending = false; }
        public void EnableAgain() { Skipped=false; userSkipped=false; remindAfter=0; fingerprint=null; Pending=false; }
        public void BeginNewEpisode(double now) { if(!userSkipped) Skipped=false; Invalidate(now); }
        public void Snooze(double now) { remindAfter = now + 600; Invalidate(now); }
        public bool Watch(Preferences p, Snapshot s, double now) {
            return !PausePolicy.Active(p,DateTime.UtcNow) && p.RemindUnsynced && p.ShowHelpers && !Skipped && now >= remindAfter && Eligible(s);
        }
        public bool Observe(Snapshot s, double now, Preferences p, bool blocked) {
            if (!Watch(p,s,now) || blocked) { Invalidate(now); lastSample=now; return false; }
            string next=s.Fingerprint();
            if(Pending && fingerprint==next) { lastSample=now; return false; }
            if (fingerprint != next || now-lastSample > 15) { fingerprint=next; stableSince=now; Pending=false; }
            lastSample=now;
            if (startup && now < p.StartupDelaySeconds || now-stableSince < p.StableSeconds || Pending) return false;
            Pending=true; return true;
        }
    }
    public class Mode {
        public string DeviceName;
        public int Width, Height, Frequency;
    }
    public class Snapshot {
        public bool Reliable, IsClone, Scale125, Desired;
        public int AvailableTargets, ActiveTargets, ActiveSources;
        public Mode[] Modes;
        public bool Resolution1080 {
            get { return Modes!=null && Modes.Length>0 && Modes.All(m=>m!=null && m.Width==1920 && m.Height==1080); }
        }
        public bool MeetsTarget {
            get { return Reliable && AvailableTargets>=1 && ActiveTargets==AvailableTargets &&
                (AvailableTargets==1 ? ActiveSources==1 : IsClone && ActiveSources==1) && Resolution1080 && Scale125; }
        }
        public string Fingerprint() {
            return Reliable + ":" + AvailableTargets + ":" + ActiveTargets + ":" + ActiveSources + ":" + IsClone + ":" + Scale125 + ":" +
                string.Join("|", (Modes ?? new Mode[0]).OrderBy(m => m.DeviceName).Select(m => m.DeviceName + ":" + m.Width + "x" + m.Height + "@" + m.Frequency));
        }
        public string Summary() {
            if (!Reliable) return "正在等待螢幕連線資訊";
            string topology = AvailableTargets <= 1 ? "單螢幕" : (IsClone && ActiveTargets == AvailableTargets ? (Resolution1080 ? "同步顯示" : "同步顯示，解析度待校正") : "尚未全部同步");
            string resolution = string.Join(" / ", (Modes ?? new Mode[0]).Select(m => m.Width + " × " + m.Height).Distinct());
            return AvailableTargets + " 個螢幕 · " + topology + "\n" + resolution + (Scale125 ? " · 已儲存 125% 縮放" : " · 縮放尚未設為 125%");
        }
    }
    // Pure state machine: auto sync only belongs to an explicit startup session.
    internal sealed class StartupGate {
        public bool Armed, Finished;
        public double? CountdownAt;
        private string fingerprint;
        private double stableSince, lastSample = -100;
        public StartupGate(bool armed) { Armed = armed; }
        public void Cancel() { Finished = true; CountdownAt = null; }
        public void Invalidate(double now) { fingerprint = null; stableSince = now; CountdownAt = null; }
        public string Observe(Snapshot snapshot, double now, Preferences settings, bool blocked=false) {
            if(PausePolicy.Active(settings,DateTime.UtcNow)) Cancel(); if (!Armed || Finished || !settings.AutoSync) return "idle";
            if(blocked) { Invalidate(now); lastSample=now; return "waiting"; }
            if (now >= Math.Max(360, settings.StartupDelaySeconds + settings.StableSeconds + 30)) { Cancel(); return "expired"; }
            if (snapshot == null || !snapshot.Reliable || snapshot.ActiveTargets < 1 || snapshot.Modes == null || snapshot.Modes.Length == 0) {
                Invalidate(now); lastSample = now; return "waiting";
            }
            string next = snapshot.Fingerprint();
            if (fingerprint != next || now - lastSample > 25) { fingerprint = next; stableSince = now; CountdownAt = null; }
            lastSample = now;
            if (now < settings.StartupDelaySeconds || now - stableSince < settings.StableSeconds) return "waiting";
            if (snapshot.Desired) { Cancel(); return "already"; }
            if (!CountdownAt.HasValue) CountdownAt = now;
            if (now - CountdownAt.Value < 15) return "countdown";
            Cancel(); return "apply";
        }
    }
    // Persistent classroom monitoring is separate from the one-shot startup gate.
    internal sealed class ClassroomGate {
        private string fingerprint;
        private double stableSince, lastSample=-100, nextAttempt, healthySince=-1;
        private int failures;
        private readonly Queue<double> attempts=new Queue<double>();
        public bool Skipped { get; private set; }
        public double? CountdownAt { get; private set; }
        public bool Watching { get; private set; }
        public bool Exhausted { get { return failures>=2; } }
        public void Invalidate() { fingerprint=null; CountdownAt=null; Watching=false; healthySince=-1; }
        public void Skip() { Skipped=true; Invalidate(); }
        public void Resume() { Skipped=false; failures=0; Invalidate(); }
        public void ManualSucceeded() { failures=0; Invalidate(); }
        public void Completed(bool success,double now) {
            if(!success) failures++;
            nextAttempt=now+60; Invalidate();
        }
        public string Observe(Snapshot s,double now,Preferences p,bool blocked) {
            while(attempts.Count>0 && now-attempts.Peek()>=1800) attempts.Dequeue();
            if(!p.ClassroomMode || Skipped || blocked || PausePolicy.Active(p,DateTime.UtcNow) ||
                s==null || !s.Reliable || s.ActiveTargets<1 || s.Modes==null || s.Modes.Length==0) {
                Invalidate(); lastSample=now; return "idle";
            }
            string next=s.Fingerprint();
            if(fingerprint!=next || now-lastSample>10) { Invalidate(); fingerprint=next; stableSince=now; }
            lastSample=now;
            if(s.MeetsTarget) {
                CountdownAt=null; Watching=failures>0;
                if(healthySince<0) healthySince=now;
                if(now-healthySince>=p.StableSeconds) { failures=0; Watching=false; }
                return "healthy";
            }
            healthySince=-1;
            if(Exhausted) { Watching=false; return "failed"; }
            if(attempts.Count>=3) { Watching=false; return "limited"; }
            Watching=true;
            if(now<nextAttempt || now<p.StartupDelaySeconds || now-stableSince<p.StableSeconds) return "waiting";
            if(!CountdownAt.HasValue) CountdownAt=now;
            if(now-CountdownAt.Value<15) return "countdown";
            attempts.Enqueue(now); nextAttempt=now+60; Invalidate(); return "apply";
        }
    }
    internal static class Store {
        public static readonly string DirectoryPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DisplaySync1080");
        public static readonly string SettingsPath = Path.Combine(DirectoryPath, "HelperSettings.xml");
        public static readonly string LogPath = Path.Combine(DirectoryPath, "Helper.log");
        public static void Log(string message) {
            try {
                Directory.CreateDirectory(DirectoryPath);
                if (File.Exists(LogPath) && new FileInfo(LogPath).Length > 2 * 1024 * 1024) {
                    string old = LogPath + ".1"; if (File.Exists(old)) File.Delete(old); File.Move(LogPath, old);
                }
                File.AppendAllText(LogPath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "  " + message + Environment.NewLine, Encoding.UTF8);
            } catch { }
        }
        public static Preferences ApplyClassroomDefaults(Preferences p,string path) {
            if(File.Exists(path) && p.ClassroomProfileVersion<1) {
                var defaults=ReadPreferences(path);
                if(defaults.ClassroomMode) {
                    p.ClassroomMode=true; p.StartAtLogin=true; p.ShowHelpers=true;
                    p.RemindUnsynced=true; p.SmartHide=true; p.ClassroomProfileVersion=1;
                    p.StartupDelaySeconds=defaults.StartupDelaySeconds; p.StableSeconds=defaults.StableSeconds;
                    p.RemindersPausedUntilUtcTicks=0;
                }
            }
            return p;
        }
        public static Preferences Load() {
            Preferences p;
            try {
                p=ReadPreferences(SettingsPath);
            } catch (FileNotFoundException) { p=new Preferences(); }
            catch (DirectoryNotFoundException) { p=new Preferences(); }
            catch (Exception e) { Log("設定無法讀取，停止自動同步："+e.Message); return new Preferences(); }
            try { return ApplyClassroomDefaults(p,Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"ClassroomDefaults.xml")); }
            catch(Exception e) { Log("教室預設讀取失敗："+e.Message); return p; }
        }
        public static void Save(Preferences p) {
            WritePreferences(SettingsPath,p);
        }
        internal static Preferences ReadPreferences(string path) {
            using(var stream=File.OpenRead(path)) { var p=(Preferences)new XmlSerializer(typeof(Preferences)).Deserialize(stream); p.Normalize(); return p; }
        }
        internal static void WritePreferences(string path, Preferences p) {
            p.Normalize(); Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temporary = path + ".tmp";
            using (var stream = File.Create(temporary)) new XmlSerializer(typeof(Preferences)).Serialize(stream, p);
            if (File.Exists(path)) File.Replace(temporary, path, null); else File.Move(temporary, path);
        }
        public const string RunPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        public const string RunName = "DisplaySync1080.Helper";
        public static bool StartupEnabled() {
            using (var key = Registry.CurrentUser.OpenSubKey(RunPath)) return key != null && key.GetValue(RunName) != null;
        }
        public static bool MachineStartupEnabled() {
            using (var key = Registry.LocalMachine.OpenSubKey(RunPath)) {
                string value=key==null ? null : key.GetValue("DisplaySync1080") as string;
                return !string.IsNullOrEmpty(value) && value.IndexOf("DisplayHelper.exe",StringComparison.OrdinalIgnoreCase)>=0;
            }
        }
        public static bool LegacyStartupEnabled() {
            using (var key = Registry.LocalMachine.OpenSubKey(RunPath)) {
                string value=key == null ? null : key.GetValue("DisplaySync1080") as string;
                return !string.IsNullOrEmpty(value) && value.IndexOf("DisplayHelper.exe",StringComparison.OrdinalIgnoreCase)<0;
            }
        }
        public static void SetStartup(bool enabled) {
            using (var key = Registry.CurrentUser.CreateSubKey(RunPath)) {
                if (enabled) key.SetValue(RunName, "\"" + Application.ExecutablePath + "\" --startup");
                else key.DeleteValue(RunName, false);
            }
        }
        public static void SaveStartupPreferences(Preferences p) {
            // Keep the login entry and preference file consistent if writing either one fails.
            if(MachineStartupEnabled()) { Save(p); return; }
            object previous;
            using(var key=Registry.CurrentUser.OpenSubKey(RunPath)) previous=key==null ? null : key.GetValue(RunName);
            try { SetStartup(p.StartAtLogin); Save(p); }
            catch {
                try { using(var key=Registry.CurrentUser.CreateSubKey(RunPath)) { if(previous==null) key.DeleteValue(RunName,false); else key.SetValue(RunName,previous); } } catch { }
                throw;
            }
        }
    }
    internal sealed class WorkerResult { public int Code; public string Output, Error; public bool TimedOut; }
    internal static class Worker {
        public static Task<WorkerResult> Run(string arguments, int timeoutSeconds) {
            return Task.Run(() => {
                var watch = Stopwatch.StartNew();
                string script = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "DisplaySync1080.ps1");
                if (!File.Exists(script)) throw new FileNotFoundException("找不到校正核心，請完整解壓縮程式資料夾。", script);
                string powershell = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), @"WindowsPowerShell\v1.0\powershell.exe");
                var info = new ProcessStartInfo(powershell, "-NoProfile -NonInteractive -ExecutionPolicy Bypass -STA -File \"" + script + "\" " + arguments);
                info.UseShellExecute = false; info.CreateNoWindow = true; info.WindowStyle = ProcessWindowStyle.Hidden;
                info.RedirectStandardOutput = true; info.RedirectStandardError = true;
                info.StandardOutputEncoding = Encoding.UTF8; info.StandardErrorEncoding = Encoding.UTF8;
                using (var process = new Process { StartInfo = info }) {
                    process.Start();
                    Task<string> output = process.StandardOutput.ReadToEndAsync();
                    Task<string> error = process.StandardError.ReadToEndAsync();
                    bool exited = process.WaitForExit(timeoutSeconds * 1000);
                    if (!exited) {
                        try { process.Kill(); } catch (InvalidOperationException) { }
                        if (!process.WaitForExit(5000)) throw new TimeoutException("背景工作仍在結束中，請查看日誌後再嘗試。");
                    }
                    var result = new WorkerResult { Code = exited ? process.ExitCode : -1, Output = output.Result.Trim(), Error = error.Result.Trim(), TimedOut = !exited };
                    Store.Log(arguments + " 結束；耗時=" + watch.Elapsed.TotalSeconds.ToString("F1") + "s；exit=" + result.Code + "; timeout=" + result.TimedOut);
                    if (result.Code != 0) Store.Log(result.Error);
                    return result;
                }
            });
        }
    }
    internal static class Art {
        public static readonly Color Ink = Color.FromArgb(28, 57, 65), Mint = Color.FromArgb(112, 220, 184), Paper = Color.FromArgb(246, 250, 247), Teal = Color.FromArgb(24, 117, 103);
        public static GraphicsPath Round(RectangleF r, float radius) {
            var p = new GraphicsPath(); float d = radius * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right-d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right-d, r.Bottom-d, d, d, 0, 90); p.AddArc(r.X, r.Bottom-d, d, d, 90, 90); p.CloseFigure(); return p;
        }
        public static void FillRound(Graphics g, Color color, RectangleF r, float radius) { using (var b = new SolidBrush(color)) using (var p = Round(r, radius)) g.FillPath(b, p); }
        public static void Draw(Graphics g, Rectangle bounds, bool busy) {
            var state = g.Save(); g.TranslateTransform(bounds.X, bounds.Y); g.ScaleTransform(bounds.Width/128f, bounds.Height/128f); g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var shadow = new SolidBrush(Color.FromArgb(26, 40, 72, 61))) g.FillEllipse(shadow, 26, 111, 80, 10);
            using (var pen = new Pen(Ink, 5) { StartCap = LineCap.Round, EndCap = LineCap.Round }) {
                g.DrawLine(pen, 64, 24, 68, 13);
                using (var b = new SolidBrush(Color.FromArgb(255, 200, 102))) g.FillEllipse(b, 63, 4, 13, 13);
                g.DrawLine(pen, 37, 103, 31, 113); g.DrawLine(pen, 88, 103, 94, 113);
                g.DrawLine(pen, 19, 62, 9, 72); g.DrawLine(pen, 108, 60, 117, 47);
                FillRound(g, Mint, new RectangleF(17, 23, 94, 80), 23);
                using (var p = Round(new RectangleF(17, 23, 94, 80), 23)) g.DrawPath(pen, p);
                FillRound(g, Color.FromArgb(238, 255, 246), new RectangleF(28, 35, 72, 54), 15);
                using (var b = new SolidBrush(Ink)) { g.FillEllipse(b, 43, 53, 7, busy ? 3 : 11); g.FillEllipse(b, 77, 53, 7, busy ? 3 : 11); }
                using (var b = new SolidBrush(Color.FromArgb(247, 170, 152))) { g.FillEllipse(b, 34, 66, 12, 6); g.FillEllipse(b, 82, 66, 12, 6); }
                using (var smile = new Pen(Ink, 3) { StartCap = LineCap.Round, EndCap = LineCap.Round }) g.DrawArc(smile, 55, 62, 18, 12, 10, 160);
                using (var b = new SolidBrush(Teal)) g.FillEllipse(b, 59, 94, 6, 4);
            }
            g.Restore(state);
        }
        public static Bitmap Bitmap(int size) { var b = new Bitmap(size, size, PixelFormat.Format32bppArgb); using (var g = Graphics.FromImage(b)) { g.Clear(Color.Transparent); Draw(g, new Rectangle(0, 0, size, size), false); } return b; }
        // Premultiplied alpha is required by UpdateLayeredWindow; the mascot itself stays opaque.
        public static Bitmap Bubble(int size, bool busy, bool hovered) {
            var bitmap=new Bitmap(size,size,PixelFormat.Format32bppPArgb);
            using(var g=Graphics.FromImage(bitmap)) {
                g.Clear(Color.Transparent); g.SmoothingMode=SmoothingMode.AntiAlias;
                g.ScaleTransform(size/128f,size/128f);
                var shell=new RectangleF(8,8,112,112);
                using(var shade=new Pen(Color.FromArgb(hovered ? 40 : 27,19,59,55),3.2f))
                    g.DrawEllipse(shade,8,9,112,112);
                using(var film=new LinearGradientBrush(shell,Color.FromArgb(hovered ? 25 : 10,255,255,255),Color.FromArgb(hovered ? 25 : 13,137,231,207),LinearGradientMode.ForwardDiagonal))
                    g.FillEllipse(film,shell);
                using(var rim=new Pen(Color.FromArgb(hovered ? 150 : 95,199,247,231),1.7f))
                    g.DrawEllipse(rim,shell);
                Draw(g,new Rectangle(10,10,108,108),busy);
                using(var glint=new Pen(Color.FromArgb(hovered ? 210 : 146,255,255,255),2.1f) {StartCap=LineCap.Round,EndCap=LineCap.Round})
                    g.DrawArc(glint,10,10,108,108,207,57);
                using(var glint=new Pen(Color.FromArgb(hovered ? 130 : 72,213,255,242),1.3f) {StartCap=LineCap.Round,EndCap=LineCap.Round})
                    g.DrawArc(glint,10,10,108,108,24,38);
            }
            return bitmap;
        }
        public static void Export(string directory) {
            Directory.CreateDirectory(directory);
            using (var b = Bitmap(512)) b.Save(Path.Combine(directory, "helper.png"), ImageFormat.Png);
            int[] sizes = { 16, 24, 32, 48, 64, 128, 256 }; var images = new List<byte[]>();
            foreach (int size in sizes) using (var b = Bitmap(size)) using (var ms = new MemoryStream()) { b.Save(ms, ImageFormat.Png); images.Add(ms.ToArray()); }
            using (var writer = new BinaryWriter(File.Create(Path.Combine(directory, "helper.ico")))) {
                writer.Write((ushort)0); writer.Write((ushort)1); writer.Write((ushort)sizes.Length); int offset = 6 + 16*sizes.Length;
                for (int i=0; i<sizes.Length; i++) { writer.Write((byte)(sizes[i] == 256 ? 0 : sizes[i])); writer.Write((byte)(sizes[i] == 256 ? 0 : sizes[i])); writer.Write((byte)0); writer.Write((byte)0); writer.Write((ushort)1); writer.Write((ushort)32); writer.Write(images[i].Length); writer.Write(offset); offset += images[i].Length; }
                foreach (byte[] data in images) writer.Write(data);
            }
        }
    }
    internal sealed class MascotView : Control {
        public bool Busy;
        public MascotView() { SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true); BackColor = Color.Transparent; }
        protected override void OnPaint(PaintEventArgs e) { base.OnPaint(e); Art.Draw(e.Graphics, ClientRectangle, Busy); }
    }
    internal sealed class BuddyForm : Form {
        public readonly string Device;
        private bool busy, hovered, ready, rendering, reportedFailure;
        private Bitmap surface;
        private readonly Action<Point> open;
        private readonly ToolTip tip=new ToolTip();
        private readonly Preferences appearance;
        internal bool SurfacePresented { get; private set; }
        public bool Busy {
            get { return busy; }
            set { if(busy==value) return; busy=value; RebuildSurface(); }
        }
        public BuddyForm(Screen screen, Action<Point> openMenu, Preferences preferences=null) {
            Device=screen.DeviceName; open=openMenu; appearance=(preferences ?? new Preferences()).Copy();
            FormBorderStyle=FormBorderStyle.None; ShowInTaskbar=false; TopMost=true;
            StartPosition=FormStartPosition.Manual; AutoScaleMode=AutoScaleMode.None; Cursor=Cursors.Hand;
            AccessibleName="螢幕豆豆，點選開啟螢幕管理";
            Size=new Size(76,76); Position(screen);
            ready=true; RebuildSurface();
            tip.SetToolTip(this,"螢幕豆豆 · 點我管理螢幕");
        }
        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams {
            get { var p=base.CreateParams; p.ExStyle|=0x08000000 | 0x80 | 0x80000; return p; }
        }
        public void Position(Screen screen) {
            uint dpi=96; try { if(IsHandleCreated) dpi=Native.GetDpiForWindow(Handle); } catch(EntryPointNotFoundException) { }
            Bounds=Placement.BuddyBounds(screen.WorkingArea,appearance.BuddySize,appearance.BuddyCorner,dpi/96f);
        }
        private void RebuildSurface() {
            if(!ready || IsDisposed || Disposing || Width<=0 || Height<=0) return;
            var next=Art.Bubble(Math.Min(Width,Height),busy,hovered);
            var old=surface; surface=next; if(old!=null) old.Dispose();
            PresentSurface();
        }
        private void PresentSurface() {
            if(!ready || surface==null || !IsHandleCreated || IsDisposed || Disposing || rendering) return;
            rendering=true;
            try {
                LayeredSurface.Present(Handle,Location,surface);
                SurfacePresented=true; reportedFailure=false;
            } catch(System.ComponentModel.Win32Exception e) {
                SurfacePresented=false;
                if(!reportedFailure) { Store.Log("透明豆豆繪製失敗；仍可由系統匣開啟："+e.Message); reportedFailure=true; }
            } finally { rendering=false; }
        }
        internal bool AcceptsPoint(Point point) {
            return surface!=null && point.X>=0 && point.Y>=0 && point.X<surface.Width && point.Y<surface.Height && surface.GetPixel(point.X,point.Y).A!=0;
        }
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); PresentSurface(); }
        protected override void OnHandleDestroyed(EventArgs e) { SurfacePresented=false; base.OnHandleDestroyed(e); }
        protected override void OnResize(EventArgs e) { base.OnResize(e); RebuildSurface(); }
        protected override void OnLocationChanged(EventArgs e) { base.OnLocationChanged(e); PresentSurface(); }
        protected override void OnVisibleChanged(EventArgs e) {
            base.OnVisibleChanged(e);
            if(Visible) { hovered=false; RebuildSurface(); }
        }
        // The layered bitmap owns all painting. Never paint an opaque WinForms background.
        protected override void OnPaintBackground(PaintEventArgs e) { }
        protected override void OnPaint(PaintEventArgs e) { }
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hovered=true; RebuildSurface(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hovered=false; RebuildSurface(); }
        protected override void OnMouseUp(MouseEventArgs e) {
            base.OnMouseUp(e);
            if((e.Button==MouseButtons.Left || e.Button==MouseButtons.Right) && AcceptsPoint(e.Location)) open(new Point(Left,Top));
        }
        protected override void WndProc(ref Message m) {
            base.WndProc(ref m);
            if(m.Msg==0x02E0 && !IsDisposed && IsHandleCreated) BeginInvoke((Action)(()=>{
                if(!IsDisposed && IsHandleCreated) Position(Screen.FromHandle(Handle));
            }));
        }
        protected override void Dispose(bool disposing) {
            if(disposing) { ready=false; tip.Dispose(); if(surface!=null) { surface.Dispose(); surface=null; } }
            base.Dispose(disposing);
        }
    }
    internal static class LayeredSurface {
        [StructLayout(LayoutKind.Sequential)] private struct NativePoint { public int X,Y; public NativePoint(int x,int y) {X=x;Y=y;} }
        [StructLayout(LayoutKind.Sequential)] private struct NativeSize { public int Width,Height; public NativeSize(int width,int height) {Width=width;Height=height;} }
        [StructLayout(LayoutKind.Sequential,Pack=1)] private struct Blend { public byte Operation,Flags,Opacity,Format; }
        [StructLayout(LayoutKind.Sequential)] private struct BitmapInfo {
            public uint Size; public int Width,Height; public ushort Planes,BitCount;
            public uint Compression,SizeImage; public int XPelsPerMeter,YPelsPerMeter; public uint ColorsUsed,ColorsImportant;
            public uint Color;
        }
        [DllImport("user32.dll",SetLastError=true)] private static extern IntPtr GetDC(IntPtr window);
        [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr window,IntPtr dc);
        [DllImport("gdi32.dll",SetLastError=true)] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll",SetLastError=true)] private static extern IntPtr CreateDIBSection(IntPtr dc,ref BitmapInfo info,uint usage,out IntPtr bits,IntPtr section,uint offset);
        [DllImport("gdi32.dll",SetLastError=true)] private static extern IntPtr SelectObject(IntPtr dc,IntPtr obj);
        [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
        [DllImport("user32.dll",SetLastError=true)] private static extern bool UpdateLayeredWindow(IntPtr window,IntPtr destinationDc,ref NativePoint destination,ref NativeSize size,IntPtr sourceDc,ref NativePoint source,uint key,ref Blend blend,uint flags);
        public static void Present(IntPtr window,Point location,Bitmap bitmap) {
            IntPtr screen=IntPtr.Zero, memory=IntPtr.Zero, dib=IntPtr.Zero, previous=IntPtr.Zero, bits;
            try {
                screen=GetDC(IntPtr.Zero); if(screen==IntPtr.Zero) throw new System.ComponentModel.Win32Exception();
                memory=CreateCompatibleDC(screen); if(memory==IntPtr.Zero) throw new System.ComponentModel.Win32Exception();
                var info=new BitmapInfo {Size=40,Width=bitmap.Width,Height=-bitmap.Height,Planes=1,BitCount=32};
                dib=CreateDIBSection(screen,ref info,0,out bits,IntPtr.Zero,0);
                if(dib==IntPtr.Zero || bits==IntPtr.Zero) throw new System.ComponentModel.Win32Exception();
                // A top-down 32-bit DIB preserves the premultiplied alpha, unlike color-key conversion.
                var data=bitmap.LockBits(new Rectangle(Point.Empty,bitmap.Size),ImageLockMode.ReadOnly,PixelFormat.Format32bppPArgb);
                try {
                    int rowBytes=bitmap.Width*4; byte[] row=new byte[rowBytes];
                    for(int y=0;y<bitmap.Height;y++) {
                        Marshal.Copy(IntPtr.Add(data.Scan0,y*data.Stride),row,0,rowBytes);
                        Marshal.Copy(row,0,IntPtr.Add(bits,y*rowBytes),rowBytes);
                    }
                } finally { bitmap.UnlockBits(data); }
                previous=SelectObject(memory,dib);
                if(previous==IntPtr.Zero || previous==new IntPtr(-1)) throw new System.ComponentModel.Win32Exception();
                var destination=new NativePoint(location.X,location.Y); var source=new NativePoint(0,0);
                var size=new NativeSize(bitmap.Width,bitmap.Height); var blend=new Blend {Opacity=255,Format=1};
                if(!UpdateLayeredWindow(window,screen,ref destination,ref size,memory,ref source,0,ref blend,2))
                    throw new System.ComponentModel.Win32Exception();
            } finally {
                if(previous!=IntPtr.Zero && previous!=new IntPtr(-1)) SelectObject(memory,previous);
                if(dib!=IntPtr.Zero) DeleteObject(dib);
                if(memory!=IntPtr.Zero) DeleteDC(memory);
                if(screen!=IntPtr.Zero) ReleaseDC(IntPtr.Zero,screen);
            }
        }
    }
    internal static class Native {
        [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr window);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr window, out Rect rect);
        [DllImport("user32.dll")] public static extern IntPtr GetShellWindow();
        [DllImport("user32.dll", CharSet=CharSet.Unicode)] private static extern int GetClassName(IntPtr window, StringBuilder name, int size);
        private delegate bool WindowCallback(IntPtr window,IntPtr state);
        [DllImport("user32.dll")] private static extern bool EnumWindows(WindowCallback callback,IntPtr state);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);
        [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr window,int attribute,out int value,int size);
        [StructLayout(LayoutKind.Sequential)] public struct Rect { public int Left, Top, Right, Bottom; }
        public static bool CoversScreen(Rectangle window,Rectangle screen) {
            return window.Left<=screen.Left && window.Top<=screen.Top && window.Right>=screen.Right && window.Bottom>=screen.Bottom;
        }
        public static bool IsFullscreen(Screen screen) {
            bool found=false;
            // A presentation can remain fullscreen on the TV while the teacher uses another window.
            EnumWindows((hwnd,state)=>{
                Rect r; int cloaked;
                if(!IsWindowVisible(hwnd) || IsIconic(hwnd) || hwnd==GetShellWindow() || !GetWindowRect(hwnd,out r)) return true;
                if(DwmGetWindowAttribute(hwnd,14,out cloaked,4)==0 && cloaked!=0) return true;
                var name=new StringBuilder(256); GetClassName(hwnd,name,name.Capacity);
                if(name.ToString()=="WorkerW" || name.ToString()=="Progman" || name.ToString().StartsWith("Shell_")) return true;
                found=CoversScreen(Rectangle.FromLTRB(r.Left,r.Top,r.Right,r.Bottom),screen.Bounds);
                return !found;
            },IntPtr.Zero);
            return found;
        }
    }
    internal sealed class Dashboard : Form {
        protected override bool ShowWithoutActivation { get { return true; } }
        private readonly Label status, detail;
        private readonly Button sync, postpone, helpers;
        private readonly MascotView mascot;
        private bool countingDown, resumeHiding;
        public Dashboard(Action apply, Action settings, Action logs, Action hide, Action cancel, Icon icon, Action hideAll=null, Action stay=null, Action resume=null) {
            Text = "螢幕豆豆 · 螢幕管理小幫手"; Icon = icon; BackColor = Art.Paper; ForeColor = Art.Ink;
            Font = new Font("Microsoft JhengHei UI", 10); AutoScaleDimensions = new SizeF(96, 96); AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(390, 482); FormBorderStyle = FormBorderStyle.FixedSingle; MaximizeBox = false; MinimizeBox = false;
            StartPosition = FormStartPosition.Manual;
            mascot = new MascotView { Bounds = new Rectangle(24, 22, 84, 84) }; Controls.Add(mascot);
            // Let the label measure the full CJK font height, including its descent.
            AddLabel("螢幕豆豆", 123, 25, 230, 46, 21, true).AutoSize = true;
            AddLabel("準備好時，再一起同步。", 125, 76, 240, 25, 10, false);
            var card = new Panel { Bounds = new Rectangle(24, 123, 342, 111), BackColor = Color.White }; Controls.Add(card);
            var eyebrow = new Label { Text = "目前的螢幕", Bounds = new Rectangle(16, 12, 300, 22), ForeColor = Art.Teal, Font = new Font(Font.FontFamily, 9, FontStyle.Bold) }; card.Controls.Add(eyebrow);
            status = new Label { Text = "正在讀取螢幕狀態…", Bounds = new Rectangle(16, 40, 310, 64), Font = new Font(Font.FontFamily, 11) }; card.Controls.Add(status);
            sync = AddButton("立即同步螢幕", 24, 250, 342, 48, apply, true);
            detail = AddLabel("按下立即同步即開始處理，畫面可能短暫閃爍。", 25, 310, 340, 46, 9, false);
            AddButton("啟動與進階設定", 24, 363, 166, 38, settings, false);
            AddButton("查看執行日誌", 200, 363, 166, 38, logs, false);
            helpers = AddButton("暫時隱藏豆豆", 24, 411, 166, 32, () => { if(countingDown && hideAll!=null) hideAll(); else hide(); }, false);
            postpone = AddButton("略過本次自動同步", 200, 411, 166, 32, () => { if(countingDown && stay!=null) stay(); else if(resumeHiding && resume!=null) resume(); else cancel(); }, false);
            AddLabel("DisplaySync1080  2.5.0  ·  Dennis.Z", 25, 454, 340, 18, 8, false);
        }
        private Label AddLabel(string text, int x, int y, int w, int h, float size, bool bold) {
            var label = new Label { Text = text, Bounds = new Rectangle(x,y,w,h), Font = new Font(Font.FontFamily,size,bold ? FontStyle.Bold : FontStyle.Regular), ForeColor = bold ? Art.Ink : Color.FromArgb(89,112,113) }; Controls.Add(label); return label;
        }
        private Button AddButton(string text, int x, int y, int w, int h, Action action, bool primary) {
            var b = new Button { Text=text, Bounds=new Rectangle(x,y,w,h), FlatStyle=FlatStyle.Flat, BackColor=primary ? Art.Teal : Color.White, ForeColor=primary ? Color.White : Art.Ink, Cursor=Cursors.Hand, Font=new Font(Font.FontFamily,primary ? 12 : 9, primary ? FontStyle.Bold : FontStyle.Regular) };
            b.FlatAppearance.BorderColor = Color.FromArgb(216,229,221); b.FlatAppearance.BorderSize = primary ? 0 : 1; b.Click += (s,e) => action(); Controls.Add(b); return b;
        }
        public void RefreshState(string summary, string message, bool busy, bool pending, bool helpersVisible=true, int? remaining=null, bool canResumeHide=false, bool singleScreen=false) {
            countingDown=remaining.HasValue; resumeHiding=canResumeHide && !countingDown; status.Text=summary;
            detail.Text=countingDown ? (singleScreen ? "單螢幕已穩定，" : "螢幕已同步，")+remaining.Value+" 秒後自動隱藏視窗與豆豆。" : message;
            sync.Enabled=!busy; sync.Text=busy ? "正在同步，請稍候…" : "立即同步螢幕";
            mascot.Busy=busy; mascot.Invalidate(); postpone.Enabled=pending || countingDown || resumeHiding;
            postpone.Text=countingDown ? "保持顯示" : resumeHiding ? "恢復自動隱藏" : "略過本次自動同步";
            helpers.Text=countingDown ? "立即隱藏" : (helpersVisible ? "暫時隱藏豆豆" : "顯示浮動小幫手");
        }
    }
    internal sealed class ReminderBubble : Form {
        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams { get { var p=base.CreateParams; p.ExStyle |= 0x80; return p; } }
        private readonly Preferences appearance;
        public ReminderBubble(Action sync, Action later, Action skip, Action disable, Preferences preferences=null) {
            appearance=(preferences ?? new Preferences()).Copy();
            Text="豆豆的同步提醒"; AccessibleName=Text; ShowInTaskbar=false; TopMost=true;
            FormBorderStyle=FormBorderStyle.None; StartPosition=FormStartPosition.Manual;
            BackColor=Art.Paper; ForeColor=Art.Ink; Font=new Font("Microsoft JhengHei UI",10);
            AutoScaleDimensions=new SizeF(96,96); AutoScaleMode=AutoScaleMode.Dpi; ClientSize=new Size(392,234);
            DoubleBuffered=true; KeyPreview=true; KeyDown+=(s,e)=>{ if(e.KeyCode==Keys.Escape) skip(); };
            Controls.Add(new MascotView { Bounds=new Rectangle(18,16,44,44) });
            Controls.Add(new Label { Text="偵測到顯示設定待校正", AutoSize=true, Location=new Point(72,17), Font=new Font(Font.FontFamily,15,FontStyle.Bold) });
            Controls.Add(new Label { Text="是否需要幫忙呢？", Bounds=new Rectangle(74,51,285,27) });
            Controls.Add(new Label { Text="複製顯示 · 1080p · 儲存 125% 縮放\n畫面可能短暫閃爍，按下立即同步即開始。", Bounds=new Rectangle(24,85,346,43), Font=new Font(Font.FontFamily,9), ForeColor=Color.FromArgb(89,112,113) });
            AddChoice("立即同步",24,110,sync,true);
            AddChoice("10 分鐘後提醒",144,124,later,false);
            AddChoice("本次略過",278,90,skip,false);
            var link=new LinkLabel { Text="不再提醒", AutoSize=true, Location=new Point(24,185), LinkColor=Art.Teal, ActiveLinkColor=Art.Ink };
            link.LinkClicked+=(s,e)=>disable(); Controls.Add(link);
            Controls.Add(new Label { Text="保留延伸顯示也沒關係。", AutoSize=true, Location=new Point(143,185), ForeColor=Color.FromArgb(89,112,113), Font=new Font(Font.FontFamily,9) });
        }
        private void AddChoice(string text, int left, int width, Action action, bool primary) {
            var b=new Button { Text=text, Bounds=new Rectangle(left,139,width,35), FlatStyle=FlatStyle.Flat, BackColor=primary ? Art.Teal : Color.White, ForeColor=primary ? Color.White : Art.Ink, Font=new Font(Font.FontFamily,9), Cursor=Cursors.Hand };
            b.FlatAppearance.BorderColor=Color.FromArgb(208,226,215); b.Click+=(s,e)=>action(); Controls.Add(b);
        }
        protected override void OnPaint(PaintEventArgs e) {
            base.OnPaint(e); e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
            float scale=ClientSize.Width/392f;
            using(var p=Art.Round(new RectangleF(1,1,Width-3,Height-19*scale),16*scale))
            using(var pen=new Pen(Color.FromArgb(173,211,191),2)) e.Graphics.DrawPath(pen,p);
            using(var brush=new SolidBrush(Art.Mint)) e.Graphics.FillPolygon(brush,new[] {new PointF(Width-66*scale,Height-19*scale),new PointF(Width-39*scale,Height-19*scale),new PointF(Width-39*scale,Height-2*scale)});
        }
        public void Position(Screen screen) {
            Location=Placement.BubblePoint(screen.WorkingArea,Size,appearance,Width/392f);
        }
        protected override void WndProc(ref Message m) { base.WndProc(ref m); if(m.Msg==0x02E0) BeginInvoke((Action)(()=>Position(Screen.FromHandle(Handle)))); }
    }
    internal sealed class AutoCorrectionBubble : Form {
        private readonly Label text;
        protected override bool ShowWithoutActivation { get { return true; } }
        public AutoCorrectionBubble(Action skip) {
            Text="自動校正倒數"; ShowInTaskbar=false; TopMost=true; FormBorderStyle=FormBorderStyle.FixedToolWindow;
            StartPosition=FormStartPosition.Manual; Font=new Font("Microsoft JhengHei UI",10);
            AutoScaleDimensions=new SizeF(96,96); AutoScaleMode=AutoScaleMode.Dpi; ClientSize=new Size(380,128);
            text=new Label {Bounds=new Rectangle(16,12,348,55)}; Controls.Add(text);
            var button=new Button {Text="略過本次自動校正",Bounds=new Rectangle(166,77,198,35)};
            button.Click+=(s,e)=>skip(); Controls.Add(button);
            FormClosing+=(s,e)=>{ if(e.CloseReason==CloseReason.UserClosing) { e.Cancel=true; skip(); } };
        }
        public void SetRemaining(int seconds) { text.Text=seconds+" 秒後校正為 1920×1080\n多螢幕使用複製顯示，畫面可能短暫閃爍。"; }
    }
    internal sealed class GoodbyeBubble : Form {
        private readonly Label countdown;
        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams { get { var p=base.CreateParams; p.ExStyle|=0x80; return p; } }
        private readonly Preferences appearance;
        public GoodbyeBubble(Action stay, Action hide=null, Preferences preferences=null, bool singleScreen=false) {
            appearance=(preferences ?? new Preferences()).Copy();
            Text="豆豆說再見"; ShowInTaskbar=false; TopMost=true; FormBorderStyle=FormBorderStyle.None;
            StartPosition=FormStartPosition.Manual; BackColor=Art.Paper; ForeColor=Art.Ink;
            Font=new Font("Microsoft JhengHei UI",10); AutoScaleDimensions=new SizeF(96,96); AutoScaleMode=AutoScaleMode.Dpi;
            ClientSize=new Size(392,168); DoubleBuffered=true;
            Controls.Add(new MascotView { Bounds=new Rectangle(18,16,48,48) });
            Controls.Add(new Label { Text=singleScreen ? "單螢幕設定已符合！" : "Windows 顯示設定已符合！", AutoSize=true, Location=new Point(76,17), Font=new Font(Font.FontFamily,15,FontStyle.Bold) });
            countdown=new Label { Text="豆豆先休息囉，"+appearance.HideCountdownSeconds+" 秒後再見！", AutoSize=true, Location=new Point(77,53) }; Controls.Add(countdown);
            Controls.Add(new Label { Text="我會每 "+appearance.CheckIntervalSeconds+" 秒檢查，有需要就回來。", AutoSize=true, Location=new Point(25,90), ForeColor=Art.Teal, Font=new Font(Font.FontFamily,9) });
            var button=new Button { Text="保持顯示", Bounds=new Rectangle(257,116,110,34), BackColor=Color.White, FlatStyle=FlatStyle.Flat, Cursor=Cursors.Hand };
            button.FlatAppearance.BorderColor=Art.Mint; button.Click+=(s,e)=>stay(); Controls.Add(button);
            var now=new Button { Text="立即隱藏", Bounds=new Rectangle(137,116,110,34), BackColor=Art.Teal, ForeColor=Color.White, FlatStyle=FlatStyle.Flat, Cursor=Cursors.Hand };
            now.Click+=(s,e)=>{ if(hide!=null) hide(); }; Controls.Add(now);
        }
        public void SetRemaining(int seconds) { countdown.Text="豆豆先休息囉，"+seconds+" 秒後再見！"; }
        public void Position(Screen screen) { Location=Placement.BubblePoint(screen.WorkingArea,Size,appearance,Width/392f); }
        protected override void OnPaint(PaintEventArgs e) { base.OnPaint(e); e.Graphics.SmoothingMode=SmoothingMode.AntiAlias; using(var p=Art.Round(new RectangleF(1,1,Width-3,Height-3),16)) using(var pen=new Pen(Art.Mint,2)) e.Graphics.DrawPath(pen,p); }
        protected override void WndProc(ref Message m) { base.WndProc(ref m); if(m.Msg==0x02E0) BeginInvoke((Action)(()=>Position(Screen.FromHandle(Handle)))); }
    }
    internal sealed class SettingsForm : Form {
        public readonly CheckBox AutoSync, Classroom, Helpers, Startup, Reminders, SmartHide;
        public readonly NumericUpDown Delay, Stable, BuddySize, HideSeconds, PollSeconds;
        public readonly ComboBox Corner, PauseChoice;
        public readonly TabControl Pages;
        public SettingsForm(Preferences settings, bool machineStartup, Icon icon) {
            Text="豆豆設定"; Icon=icon; Font=new Font("Microsoft JhengHei UI",10); BackColor=Art.Paper; ForeColor=Art.Ink;
            AutoScaleDimensions=new SizeF(96,96); AutoScaleMode=AutoScaleMode.Dpi; ClientSize=new Size(540,574);
            FormBorderStyle=FormBorderStyle.FixedDialog; MaximizeBox=false; MinimizeBox=false; StartPosition=FormStartPosition.CenterParent;
            Controls.Add(new Label { Text="按照你的步調", Location=new Point(24,20), AutoSize=true, Font=new Font(Font.FontFamily,19,FontStyle.Bold) });
            Pages=new TabControl { Bounds=new Rectangle(20,78,500,423), Name="PreferencesTabs" }; Controls.Add(Pages);
            var startupPage=new TabPage("啟動與同步") { BackColor=Art.Paper };
            var appearancePage=new TabPage("外觀與時間") { BackColor=Art.Paper };
            var reminderPage=new TabPage("提醒與暫停") { BackColor=Art.Paper };
            var classroomPage=new TabPage("教室模式") { BackColor=Art.Paper };
            Pages.TabPages.AddRange(new[] {startupPage,appearancePage,reminderPage,classroomPage});
            Classroom=Check(classroomPage,"教室模式：全天自動檢查與校正",18,settings.ClassroomMode);
            Classroom.CheckedChanged+=(s,e)=>{ if(Classroom.Checked) Startup.Checked=true; };
            Note(classroomPage,"只開小螢幕也會修正解析度；晚開電視後重新同步。\n使用「啟動與同步」的登入等待與連線穩定秒數。\n每次校正前倒數 15 秒，可由系統匣略過。\n\n全螢幕授課、設定視窗及暫停期間延後處理。\n失敗後至少等待 60 秒，最多連續嘗試 2 次。\n30 分鐘內最多自動校正 3 次，避免反覆閃爍。\n\n略過會停止本次執行的自動校正。\n系統匣「恢復教室自動校正」可重新啟用。\n\n還原系統請使用 InstallClassroom.cmd 部署，\n並將程式及登入啟動項目納入還原基準。",68,290);
            Startup=Check(startupPage,machineStartup ? "登入時啟動（由所有使用者安裝管理）" : "登入 Windows 時啟動小幫手",18,machineStartup || settings.StartAtLogin);
            Startup.Enabled=!machineStartup;
            AutoSync=Check(startupPage,"登入後自動同步螢幕（預設關閉）",58,settings.AutoSync);
            Delay=Number(startupPage,"登入後至少等待",112,30,240,settings.StartupDelaySeconds,"秒（30～240）");
            Stable=Number(startupPage,"連線需穩定",160,5,120,settings.StableSeconds,"秒（5～120）");
            AutoSync.CheckedChanged+=(s,e)=>{ if(AutoSync.Checked) Startup.Checked=true; };
            Note(startupPage,"穩定秒數用於提醒、自動同步與單螢幕隱藏。\n連線變動會重新計時；登入提醒另等登入等待秒數。\n全螢幕使用中暫緩自動校正、提醒與隱藏。\n\n自動同步於下次登入生效，開始前可略過。\n同步目標：複製顯示 · 1080p · 儲存 125% 縮放\n部分應用程式需重新登入才完整套用縮放。",228,150);
            Helpers=Check(appearancePage,"每次啟動時顯示豆豆",16,settings.ShowHelpers);
            SmartHide=Check(appearancePage,"智能隱藏（解析度與縮放都符合目標）",52,settings.SmartHide);
            BuddySize=Number(appearancePage,"豆豆大小",100,48,128,settings.BuddySize,"基準像素（48～128）");
            Caption(appearancePage,"所在角落",148);
            Corner=new ComboBox { DropDownStyle=ComboBoxStyle.DropDownList, Bounds=new Rectangle(198,146,220,30) };
            Corner.Items.AddRange(new object[] {"右下角","左下角","右上角","左上角"}); Corner.SelectedIndex=settings.BuddyCorner; appearancePage.Controls.Add(Corner);
            HideSeconds=Number(appearancePage,"隱藏倒數",196,3,60,settings.HideCountdownSeconds,"秒（3～60）");
            PollSeconds=Number(appearancePage,"檢查間隔",244,10,600,settings.CheckIntervalSeconds,"秒（10～600）");
            Note(appearancePage,"解析度與縮放符合目標後，才會倒數隱藏。\n接上第二個螢幕且未同步時，豆豆會回來協助。\n視窗共用倒數；穩定秒數在「啟動與同步」調整。\n大小隨 Windows 縮放，泡泡跟隨所選角落。",302,80);
            Reminders=Check(reminderPage,"未同步時顯示文字泡泡（不發出聲音）",18,settings.RemindUnsynced);
            Note(reminderPage,PausePolicy.Description(settings),65,30);
            Caption(reminderPage,"暫停提醒",115);
            PauseChoice=new ComboBox { DropDownStyle=ComboBoxStyle.DropDownList, Bounds=new Rectangle(198,112,254,30) };
            PauseChoice.Items.AddRange(new object[] {"維持目前狀態","恢復提醒","暫停 15 分鐘","暫停 1 小時","暫停 8 小時"}); PauseChoice.SelectedIndex=0; reminderPage.Controls.Add(PauseChoice);
            Note(reminderPage,"暫停期間不顯示泡泡，並略過尚未開始的自動同步。\n手動同步完成後，仍依智能隱藏設定收起介面。\n\n暫停截止時間會保存，重新啟動後仍有效。\n時間到後恢復提醒，已略過的自動同步不會補做。\n也可從系統匣豆豆圖示的右鍵選單快速暫停／恢復。\n\n關閉文字泡泡或選擇「本次略過」時，仍依你的選擇。",182,178);
            var save=new Button { Text="儲存設定", DialogResult=DialogResult.OK, Bounds=new Rectangle(284,520,112,36), BackColor=Art.Teal, ForeColor=Color.White, FlatStyle=FlatStyle.Flat };
            var cancel=new Button { Text="取消", DialogResult=DialogResult.Cancel, Bounds=new Rectangle(408,520,112,36) };
            Controls.Add(save); Controls.Add(cancel); AcceptButton=save; CancelButton=cancel;
        }
        public Preferences ReadSettings(Preferences source, DateTime utcNow) {
            var next=source.Copy();
            next.AutoSync=AutoSync.Checked; next.ClassroomMode=Classroom.Checked; next.ShowHelpers=Helpers.Checked;
            next.StartAtLogin=Startup.Checked; next.SettingsVersion=1; next.SmartHide=SmartHide.Checked;
            next.StartupDelaySeconds=(int)Delay.Value; next.StableSeconds=(int)Stable.Value; next.RemindUnsynced=Reminders.Checked;
            next.BuddySize=(int)BuddySize.Value; next.BuddyCorner=Corner.SelectedIndex;
            next.HideCountdownSeconds=(int)HideSeconds.Value; next.CheckIntervalSeconds=(int)PollSeconds.Value;
            int[] minutes={0,0,15,60,480};
            if(PauseChoice.SelectedIndex>0) PausePolicy.Set(next,minutes[PauseChoice.SelectedIndex],utcNow);
            next.Normalize(); return next;
        }
        private CheckBox Check(Control parent,string text,int y,bool value) {
            var c=new CheckBox { Text=text, Checked=value, Bounds=new Rectangle(20,y,452,30) }; parent.Controls.Add(c); return c;
        }
        private void Caption(Control parent,string text,int y) { parent.Controls.Add(new Label { Text=text, Bounds=new Rectangle(22,y+2,170,28) }); }
        private void Note(Control parent,string text,int y,int height) { parent.Controls.Add(new Label { Text=text, Bounds=new Rectangle(22,y,450,height), ForeColor=Color.FromArgb(89,112,113), Font=new Font(Font.FontFamily,9) }); }
        private NumericUpDown Number(Control parent,string text,int y,int min,int max,int value,string unit) {
            Caption(parent,text,y);
            var n=new NumericUpDown { Minimum=min, Maximum=max, Value=value, Bounds=new Rectangle(198,y,78,30) }; parent.Controls.Add(n);
            parent.Controls.Add(new Label { Text=unit, Bounds=new Rectangle(287,y+3,180,28), Font=new Font(Font.FontFamily,9) }); return n;
        }
    }
    internal static class WindowDialogs {
        public static Form LiveOwner(Form candidate) {
            // Closing a modeless dashboard disposes it. Never ask a stale or hidden form for its handle.
            return candidate!=null && !candidate.IsDisposed && !candidate.Disposing &&
                candidate.Visible && candidate.IsHandleCreated ? candidate : null;
        }
        public static DialogResult ShowSettings(SettingsForm form, Form dashboard) {
            Form owner=LiveOwner(dashboard);
            form.StartPosition=owner==null ? FormStartPosition.CenterScreen : FormStartPosition.CenterParent;
            return owner==null ? form.ShowDialog() : form.ShowDialog(owner);
        }
    }
    internal sealed class HelperContext : ApplicationContext {
        private readonly Form dispatcher = new Form();
        private readonly NotifyIcon tray;
        private readonly Icon icon;
        private readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
        private readonly List<BuddyForm> buddies = new List<BuddyForm>();
        private readonly Stopwatch lifetime = Stopwatch.StartNew();
        private readonly StartupGate gate;
        private readonly ReminderGate reminder;
        private readonly SmartHideGate smart=new SmartHideGate();
        private readonly ClassroomGate classroom=new ClassroomGate();
        private Preferences settings;
        private Snapshot snapshot;
        private Dashboard dashboard;
        private ReminderBubble bubble;
        private GoodbyeBubble goodbye;
        private AutoCorrectionBubble autoBubble;
        private bool probing, busy, exiting, dialogOpen, helpersVisible, previouslyCanHide, wasPaused;
        private int displayRevision;
        private string screenKey = "", message = "按下立即同步即開始處理，畫面可能短暫閃爍。";
        private double nextProbe=2; private string lastHideReason="";
        private readonly ToolStripMenuItem autoItem, helperItem, skipItem, pauseItem, resumeItem;
        public HelperContext(bool startup, bool show) {
            settings=Store.Load(); settings.UpgradeStartupDefaults();
            try { Store.SaveStartupPreferences(settings); }
            catch(Exception e) { message="登入啟動設定未儲存，請到設定重試："+e.Message; Store.Log(message); }
            helpersVisible=settings.ShowHelpers;
            wasPaused=RemindersPaused; gate=new StartupGate(startup && settings.AutoSync && !settings.ClassroomMode && !wasPaused); reminder=new ReminderGate(startup);
            if(Store.LegacyStartupEnabled()) message="偵測到舊版自動校正，請執行 Install.cmd 升級啟動設定。";
            icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            IntPtr ignored=dispatcher.Handle;
            tray=new NotifyIcon { Icon=icon, Text="螢幕豆豆 · 點我管理螢幕", Visible=true };
            var menu=new ContextMenuStrip(); menu.Items.Add("開啟螢幕豆豆", null, (s,e) => OpenDashboard(Cursor.Position));
            menu.Items.Add("立即同步螢幕", null, (s,e) => RequestManualSync());
            skipItem=new ToolStripMenuItem("略過本次自動同步", null, (s,e) => CancelAuto()); menu.Items.Add(skipItem);
            menu.Items.Add(new ToolStripSeparator());
            autoItem=new ToolStripMenuItem("開機自動同步", null, (s,e) => OpenSettings()); menu.Items.Add(autoItem);
            helperItem=new ToolStripMenuItem("顯示浮動小幫手", null, (s,e) => ToggleHelpers()); menu.Items.Add(helperItem);
            menu.Items.Add("啟動與進階設定…", null, (s,e) => OpenSettings()); menu.Items.Add("查看日誌", null, (s,e) => OpenLogs());
            menu.Items.Add("恢復教室自動校正",null,(s,e)=>{
                if(!settings.ClassroomMode || busy) return;
                classroom.Resume(); nextProbe=lifetime.Elapsed.TotalSeconds;
                message="教室自動校正已恢復，將重新等待連線穩定。"; RefreshUI();
            });
            pauseItem=new ToolStripMenuItem("暫停提醒");
            pauseItem.DropDownItems.Add("暫停 15 分鐘",null,(s,e)=>SetReminderPause(15));
            pauseItem.DropDownItems.Add("暫停 1 小時",null,(s,e)=>SetReminderPause(60));
            pauseItem.DropDownItems.Add("暫停 8 小時",null,(s,e)=>SetReminderPause(480));
            resumeItem=new ToolStripMenuItem("恢復提醒",null,(s,e)=>SetReminderPause(0));
            pauseItem.DropDownItems.Add(new ToolStripSeparator()); pauseItem.DropDownItems.Add(resumeItem); menu.Items.Add(pauseItem);
            menu.Items.Add(new ToolStripSeparator()); menu.Items.Add("結束小幫手", null, (s,e) => RequestExit()); tray.ContextMenuStrip=menu;
            tray.MouseClick += (s,e) => { if(e.Button==MouseButtons.Left) OpenDashboard(Cursor.Position); };
            timer.Interval=1000; timer.Tick += Tick; timer.Start();
            RebuildBuddies(); RefreshUI();
            Store.Log("小幫手啟動；startup="+startup+"；auto="+settings.AutoSync+"；不在初始化階段修改顯示設定。");
            if (show) OpenDashboard(new Point(Screen.PrimaryScreen.WorkingArea.Right-50,Screen.PrimaryScreen.WorkingArea.Bottom-100));
        }
        private string ScreensKey() { return string.Join("|", Screen.AllScreens.Select(s => s.DeviceName+":"+s.Bounds+":"+s.WorkingArea)); }
        private void RebuildBuddies() {
            foreach(var b in buddies) { b.Close(); b.Dispose(); } buddies.Clear(); screenKey=ScreensKey();
            if (!helpersVisible || smart.Hidden) return;
            // Screen enumerates desktop sources: clones share one floating window.
            foreach(var screen in Screen.AllScreens.GroupBy(s => s.Bounds).Select(g => g.First())) {
                var buddy=new BuddyForm(screen, OpenDashboard,settings); buddies.Add(buddy); buddy.Busy=busy;
                if(!Native.IsFullscreen(screen)) { buddy.Show(); buddy.Position(screen); }
            }
        }
        private void Tick(object sender, EventArgs args) {
            if (exiting) return;
            if (Program.OpenRequest.WaitOne(0)) OpenDashboard(Cursor.Position);
            double now=lifetime.Elapsed.TotalSeconds;
            bool paused=RemindersPaused;
            bool autoBlocked=paused || dialogOpen || Screen.AllScreens.Any(Native.IsFullscreen);
            if(autoBlocked) { classroom.Invalidate(); gate.Invalidate(now); CloseAutoBubble(); }
            if(!autoBlocked && autoBubble!=null) {
                double? started=settings.ClassroomMode ? classroom.CountdownAt : gate.CountdownAt;
                if(started.HasValue) autoBubble.SetRemaining(Math.Max(1,15-(int)(now-started.Value))); else CloseAutoBubble();
            }
            if(wasPaused && !paused) { reminder.Invalidate(now); nextProbe=now; message="暫停時間已到，恢復依設定檢查與提醒。"; Store.Log(message); }
            wasPaused=paused;
            if(paused && gate.Armed && !gate.Finished) gate.Cancel();
            string key=ScreensKey();
            if (key != screenKey) { displayRevision++; smart.CancelGoodbye(); CloseGoodbye(); RebuildBuddies(); classroom.Invalidate(); CloseAutoBubble(); gate.Invalidate(now); reminder.Invalidate(now); CloseReminder(); snapshot=null; nextProbe=now+3; Store.Log("桌面配置變更，重新安排狀態檢查。"); }
            foreach(var b in buddies) {
                Screen screen=Screen.AllScreens.FirstOrDefault(s => s.DeviceName==b.Device);
                if(screen==null) continue;
                bool visible=!Native.IsFullscreen(screen); if(b.Visible!=visible) { if(visible) b.Show(); else b.Hide(); }
            }
            if(ReminderBlocked()) { reminder.Invalidate(now); CloseReminder(); }
            if(!SmartGoodbyeAllowed()) { smart.CancelGoodbye(); CloseGoodbye(); }
            if(goodbye!=null && smart.GoodbyeAt.HasValue) goodbye.SetRemaining(Math.Max(1,settings.HideCountdownSeconds-(int)(now-smart.GoodbyeAt.Value)));
            if(smart.Advance(now,settings.HideCountdownSeconds)) {
                HideAllSurfaces();
            }
            if(gate.Armed && !gate.Finished && now>=Math.Max(360,settings.StartupDelaySeconds+settings.StableSeconds+30)) { gate.Cancel(); message="自動同步已略過：等待逾時。可手動同步。"; Store.Log(message); }
            if(!busy && !probing && now>=nextProbe) Probe();
            RefreshUI();
        }
        private async void Probe() {
            probing=true; nextProbe=double.MaxValue;
            int revision=displayRevision;
            try {
                var result=await Worker.Run("-HelperStatus",20);
                if(exiting) return;
                if(revision!=displayRevision) return;
                if(result.Code!=0) throw new InvalidOperationException(result.TimedOut ? "讀取螢幕狀態逾時" : "暫時無法讀取螢幕狀態");
                snapshot=new JavaScriptSerializer().Deserialize<Snapshot>(result.Output);
                if(snapshot==null) throw new InvalidOperationException("沒有收到螢幕狀態");
                if(!busy) {
                    bool blocked=dialogOpen || Screen.AllScreens.Any(Native.IsFullscreen);
                    string action=settings.ClassroomMode ? classroom.Observe(snapshot,lifetime.Elapsed.TotalSeconds,settings,blocked) :
                        gate.Observe(snapshot,lifetime.Elapsed.TotalSeconds,settings,blocked);
                    if(action=="apply") { Apply(false); }
                    else if(action=="already") { smart.CompleteSync(true); message="螢幕已符合設定，這次不需要自動同步。"; Store.Log(message); }
                    else if(action=="countdown") message="即將自動同步，可按「略過本次自動同步」。";
                    else if(action=="failed") message="自動校正連續兩次失敗，已停止。請檢查電視與訊號線，再手動同步。";
                    else if(action=="limited") message="30 分鐘內已自動校正 3 次，暫停自動嘗試；仍可手動同步。";
                }
                UpdateAutoBubble();
                UpdateSmartVisibility();
                bool show=reminder.Observe(snapshot,lifetime.Elapsed.TotalSeconds,settings,ReminderBlocked());
                if(!reminder.Pending) CloseReminder();
                if(show) ShowReminder();
            } catch(Exception e) { snapshot=null; classroom.Invalidate(); CloseAutoBubble(); UpdateSmartVisibility(); gate.Invalidate(lifetime.Elapsed.TotalSeconds); reminder.Invalidate(lifetime.Elapsed.TotalSeconds); CloseReminder(); message=e.Message+"。可稍後重試。"; Store.Log("狀態檢查失敗："+e.Message); }
            finally { probing=false; nextProbe=lifetime.Elapsed.TotalSeconds+(settings.ClassroomMode && classroom.Watching ? 3 : PollingPolicy.Delay(settings,smart.Hidden,smart.GoodbyeAt.HasValue,gate.Armed && !gate.Finished,smart.Stabilizing || helpersVisible && !reminder.Pending && reminder.Watch(settings,snapshot,lifetime.Elapsed.TotalSeconds),smart.CompletionPending)); if(!exiting) RefreshUI(); }
        }
        private bool SmartGoodbyeAllowed() {
            return smart.Allowed(RemindersPaused,helpersVisible,busy,dialogOpen,AutoPending,Screen.AllScreens.Any(Native.IsFullscreen));
        }
        private void CloseAutoBubble() {
            if(autoBubble==null) return;
            var old=autoBubble; autoBubble=null; old.Dispose();
        }
        private void UpdateAutoBubble() {
            double? started=settings.ClassroomMode ? classroom.CountdownAt : gate.CountdownAt;
            if(!started.HasValue || busy || dialogOpen || RemindersPaused || Screen.AllScreens.Any(Native.IsFullscreen)) { CloseAutoBubble(); return; }
            if(autoBubble==null) {
                autoBubble=new AutoCorrectionBubble(CancelAuto);
                autoBubble.Location=Placement.BubblePoint(Screen.PrimaryScreen.WorkingArea,autoBubble.Size,settings,1);
                autoBubble.Show();
            }
            autoBubble.SetRemaining(Math.Max(1,15-(int)(lifetime.Elapsed.TotalSeconds-started.Value)));
        }
        private void UpdateSmartVisibility() {
            if(exiting) return;
            if(previouslyCanHide && ReminderGate.Eligible(snapshot)) reminder.BeginNewEpisode(lifetime.Elapsed.TotalSeconds);
            if(snapshot!=null && snapshot.Reliable) previouslyCanHide=SmartHideGate.CanHide(snapshot);
            string action=smart.Observe(snapshot,lifetime.Elapsed.TotalSeconds,settings.SmartHide,SmartGoodbyeAllowed(),settings.StableSeconds);
            LogHideReason();
            if(!smart.GoodbyeAt.HasValue) CloseGoodbye();
            if(action=="show") {
                reminder.BeginNewEpisode(lifetime.Elapsed.TotalSeconds); RebuildBuddies();
                message="豆豆回來檢查螢幕了，未同步時可協助你。"; Store.Log(message);
            }
            if(action=="goodbye") {
                CloseReminder(); CloseGoodbye();
                if(!RemindersPaused) {
                    goodbye=new GoodbyeBubble(KeepHelpersVisible,HideAllSurfaces,settings,SmartHideGate.SingleScreen(snapshot));
                    goodbye.Position(Screen.PrimaryScreen); goodbye.Show(); goodbye.Position(Screen.PrimaryScreen);
                }
                Store.Log((SmartHideGate.SingleScreen(snapshot) ? "單螢幕已穩定 "+settings.StableSeconds+" 秒，開始 " : "兩個以上螢幕已全部同步，開始 ")+settings.HideCountdownSeconds+" 秒視窗與豆豆共同倒數。");
            }
        }
        private string AutoHideReason() {
            if(!SmartHideGate.CanHide(snapshot) || smart.Hidden || smart.GoodbyeAt.HasValue) return "";
            if(smart.SyncFailed) return "校正未完整完成；保留視窗，請查看日誌。";
            if(!settings.SmartHide) return "智能隱藏已關閉，可到設定開啟。";
            if(busy) return "正在完成同步工作，完成後會重新確認並倒數隱藏。";
            if(dialogOpen) return "設定或確認視窗開啟中，暫緩自動隱藏。";
            if(smart.Pinned) return "目前保持顯示；可按「恢復自動隱藏」重新倒數。";
            if(RemindersPaused && !smart.CompletionPending) return PausePolicy.Description(settings)+"；主動同步完成後仍會收起介面。";
            if(gate.Armed && !gate.Finished) return "開機同步尚在等待，完成後會重新確認並倒數隱藏。";
            if(Screen.AllScreens.Any(Native.IsFullscreen)) return "全螢幕使用中，離開後恢復自動隱藏。";
            if(smart.Stabilizing) return "單螢幕連線需穩定 "+settings.StableSeconds+" 秒，再開始隱藏倒數。";
            return "";
        }
        private void LogHideReason() {
            string reason=AutoHideReason();
            if(reason!=lastHideReason && reason.Length>0) Store.Log("暫不自動隱藏："+reason);
            lastHideReason=reason;
        }
        private void ResumeSmartHide() {
            if(busy || dialogOpen || !settings.SmartHide || smart.SyncFailed) return;
            smart.ResumeAutoHide(); helpersVisible=true; CloseGoodbye();
            nextProbe=lifetime.Elapsed.TotalSeconds;
            message="已恢復自動隱藏，確認單螢幕穩定或多螢幕同步後重新倒數。";
            Store.Log(message); RebuildBuddies(); RefreshUI();
        }
        private void CloseGoodbye() { if(goodbye!=null) { var old=goodbye; goodbye=null; old.Close(); old.Dispose(); } }
        private void HideAllSurfaces() {
            if(settings.SmartHide) { helpersVisible=true; smart.HideNow(); }
            else { helpersVisible=false; smart.Reset(); }
            CloseGoodbye(); CloseReminder();
            if(dashboard!=null && !dashboard.IsDisposed) dashboard.Hide();
            RebuildBuddies(); nextProbe=lifetime.Elapsed.TotalSeconds+settings.CheckIntervalSeconds;
            message="視窗與豆豆已隱藏，每 "+settings.CheckIntervalSeconds+" 秒會檢查同步狀態。"; Store.Log(message); RefreshUI();
        }
        private void KeepHelpersVisible() { HoldVisible(true); }
        private void HoldVisible(bool explicitChoice) {
            smart.KeepVisible(explicitChoice); helpersVisible=true; CloseGoodbye(); RebuildBuddies();
            message="豆豆會留在桌面；下次同步狀態改變後再依智能隱藏設定處理。"; RefreshUI();
        }
        private bool ReminderBlocked() {
            return RemindersPaused || busy || dialogOpen || !helpersVisible || smart.Hidden || smart.GoodbyeAt.HasValue || AutoPending || Screen.AllScreens.Any(Native.IsFullscreen);
        }
        private void CloseReminder() { if(bubble!=null) { var old=bubble; bubble=null; old.Close(); old.Dispose(); } }
        private void ShowReminder() {
            if(exiting || ReminderBlocked() || bubble!=null) return;
            bubble=new ReminderBubble(
                () => { OpenDashboard(Cursor.Position); RequestManualSync(); },
                () => { reminder.Snooze(lifetime.Elapsed.TotalSeconds); CloseReminder(); message="10 分鐘後會重新確認是否需要同步。"; Store.Log(message); RefreshUI(); },
                () => { reminder.Skip(); CloseReminder(); message="已略過本次提醒，仍可隨時手動同步。"; Store.Log(message); RefreshUI(); },
                DisableReminders,settings);
            bubble.Position(Screen.PrimaryScreen); bubble.Show(); bubble.Position(Screen.PrimaryScreen);
            Store.Log("連線穩定至少 "+settings.StableSeconds+" 秒，顯示未同步泡泡（不自動校正）。");
        }
        private bool RemindersPaused { get { return PausePolicy.Active(settings,DateTime.UtcNow); } }
        private void SetReminderPause(int minutes) {
            try {
                var next=settings.Copy(); PausePolicy.Set(next,minutes,DateTime.UtcNow); Store.Save(next); settings=next;
                gate.Cancel(); classroom.Invalidate(); CloseAutoBubble(); reminder.Invalidate(lifetime.Elapsed.TotalSeconds); CloseReminder(); smart.CancelCompletion(); CloseGoodbye();
                wasPaused=RemindersPaused; message=PausePolicy.Description(settings)+"；仍可隨時手動同步。";
                nextProbe=lifetime.Elapsed.TotalSeconds; Store.Log(message); RefreshUI();
            } catch(Exception e) { MessageBox.Show("無法儲存暫停設定："+e.Message,"豆豆設定"); }
        }
        private void DisableReminders() {
            try { var next=settings.Copy(); next.RemindUnsynced=false; Store.Save(next); settings=next; reminder.Skip(); CloseReminder(); message="已關閉文字泡泡，可在進階設定重新啟用。"; RefreshUI(); }
            catch(Exception e) { MessageBox.Show("無法儲存提醒設定："+e.Message); }
        }
        private bool AutoPending { get { return gate.Armed && !gate.Finished || settings.ClassroomMode && !classroom.Skipped && classroom.Watching; } }
        private void RefreshUI() {
            bool pending=AutoPending;
            autoItem.Checked=settings.AutoSync; helperItem.Checked=helpersVisible && !smart.Hidden; skipItem.Enabled=pending && !busy;
            pauseItem.Text=RemindersPaused ? PausePolicy.Description(settings) : "暫停提醒";
            resumeItem.Enabled=RemindersPaused;
            string note=message, hideReason=AutoHideReason();
            if(!busy && hideReason.Length>0) note=hideReason;
            else if(!busy && RemindersPaused && !smart.CompletionPending && !smart.SyncFailed) note=PausePolicy.Description(settings)+"；仍可隨時手動同步。";
            if(pending && !busy) {
                if(gate.CountdownAt.HasValue || classroom.CountdownAt.HasValue) note="即將自動同步，可從此處或系統匣略過。";
                else note=settings.ClassroomMode ? "教室模式：等待連線穩定／重試冷卻；全螢幕期間延後校正。" : "自動同步等待中；至少等待 "+settings.StartupDelaySeconds+" 秒，並確認連線穩定。";
            }
            tray.Text=busy ? "螢幕豆豆 · 正在同步" : RemindersPaused ? "螢幕豆豆 · "+PausePolicy.Description(settings) : (smart.Hidden ? "螢幕豆豆 · 智能隱藏中" : (gate.CountdownAt.HasValue ? "螢幕豆豆 · 即將同步，右鍵可略過" : "螢幕豆豆 · 點我管理螢幕"));
            int? remaining=smart.GoodbyeAt.HasValue ? (int?)Math.Max(1,settings.HideCountdownSeconds-(int)(lifetime.Elapsed.TotalSeconds-smart.GoodbyeAt.Value)) : null;
            if(dashboard!=null && !dashboard.IsDisposed) dashboard.RefreshState(snapshot==null ? "正在等待螢幕狀態…" : snapshot.Summary(),note,busy,pending && !busy,helpersVisible && !smart.Hidden,remaining,!busy && !dialogOpen && settings.SmartHide && SmartHideGate.CanHide(snapshot) && smart.Pinned && !smart.SyncFailed,SmartHideGate.SingleScreen(snapshot));
            foreach(var b in buddies) { if(b.Busy!=busy) { b.Busy=busy; b.Invalidate(); } }
        }
        private void OpenDashboard(Point anchor) {
            if(exiting || dialogOpen) return;
            // Explicitly opening the panel cancels the current automatic hiding episode.
            HoldVisible(false);
            if(dashboard==null || dashboard.IsDisposed) {
                var panel=new Dashboard(RequestManualSync,OpenSettings,OpenLogs,ToggleHelpers,CancelAuto,icon,HideAllSurfaces,KeepHelpersVisible,ResumeSmartHide);
                panel.Disposed+=(s,e)=>{ if(ReferenceEquals(dashboard,panel)) dashboard=null; };
                dashboard=panel;
            }
            RefreshUI();
            Rectangle area=Screen.FromPoint(anchor).WorkingArea;
            dashboard.Location=new Point(Math.Max(area.Left,Math.Min(area.Right-dashboard.Width,anchor.X-dashboard.Width+70)),Math.Max(area.Top,Math.Min(area.Bottom-dashboard.Height,anchor.Y-dashboard.Height-12)));
            dashboard.Show(); dashboard.Activate();
            if(!busy && !probing) nextProbe=lifetime.Elapsed.TotalSeconds;
        }
        private async void RequestManualSync() {
            if(busy || dialogOpen || exiting) return;
            classroom.Invalidate(); CloseAutoBubble();
            busy=true; displayRevision++;
            gate.Cancel(); reminder.Skip(false); CloseReminder(); smart.KeepVisible(false); CloseGoodbye();
            message="正在確認目前的同步狀態…"; RefreshUI();
            bool apply=false;
            try {
                int revision=displayRevision;
                var result=await Worker.Run("-HelperStatus",20);
                if(exiting) return;
                if(result.Code!=0) throw new InvalidOperationException("無法確認螢幕狀態，請稍後再試。");
                if(revision!=displayRevision) throw new InvalidOperationException("螢幕連線正在變動，請穩定後再按立即同步。");
                var current=new JavaScriptSerializer().Deserialize<Snapshot>(result.Output);
                string decision=ManualSyncDecision.FromSnapshot(current); snapshot=current;
                if(decision=="unknown") throw new InvalidOperationException("尚未取得可靠的螢幕資訊，請稍後再試。");
                if(decision=="apply") { apply=true; }
                else {
                    message="Windows 顯示設定已符合目標。"; RefreshUI(); dialogOpen=true;
                    DialogResult choice;
                    try { choice=MessageBox.Show(WindowDialogs.LiveOwner(dashboard),"Windows 顯示設定已符合目標，是否隱藏小幫手？","Windows 顯示設定已符合目標",MessageBoxButtons.YesNo,MessageBoxIcon.Information,MessageBoxDefaultButton.Button2); }
                    finally { dialogOpen=false; }
                    if(choice==DialogResult.Yes) {
                        HideAllSurfaces(); message="Windows 顯示設定已符合目標，視窗與小幫手已隱藏，系統匣仍可開啟。";
                    } else { KeepHelpersVisible(); message="Windows 顯示設定已符合目標，豆豆會繼續留在桌面。"; }
                    Store.Log("已同步，略過校正；隱藏選擇="+choice);
                }
            } catch(Exception e) { message=e.Message; Store.Log("手動同步狀態檢查："+e.Message); }
            finally { busy=false; nextProbe=lifetime.Elapsed.TotalSeconds+(smart.Hidden ? settings.CheckIntervalSeconds : 3); if(!exiting) RefreshUI(); }
            if(apply && !exiting) Apply(true);
        }
        private async void Apply(bool manual) {
            if(busy || exiting) return;
            if(!manual && (RemindersPaused || dialogOpen || Screen.AllScreens.Any(Native.IsFullscreen))) {
                classroom.Invalidate(); gate.Invalidate(lifetime.Elapsed.TotalSeconds); CloseAutoBubble(); return;
            }
            classroom.Invalidate(); CloseAutoBubble();
            busy=true; displayRevision++; snapshot=null; gate.Cancel(); reminder.Skip(false); CloseReminder(); smart.Reset(); CloseGoodbye(); RebuildBuddies(); message="正在同步，請暫時不要變更顯示設定。"; RefreshUI(); var watch=Stopwatch.StartNew();
            bool succeeded=false;
            Store.Log("開始"+(manual ? "手動" : "已授權的開機自動")+"同步。");
            try {
                var result=await Worker.Run("-Apply -Force -Silent -SingleAttempt",120);
                succeeded=!result.TimedOut && result.Code==0;
                if(result.TimedOut) message="校正逾時，已停止背景工作，無法保證還原原配置。請確認畫面後手動重試。";
                else if(result.Code==0) message="同步完成，共 "+Math.Round(watch.Elapsed.TotalSeconds)+" 秒。";
                else message="同步未完成；請查看日誌並確認螢幕連線後重試。";
                Store.Log(message);
            } catch(Exception e) { message="無法完成同步："+e.Message; Store.Log(message); }
            finally { busy=false; if(settings.ClassroomMode) { if(manual && succeeded) classroom.ManualSucceeded(); classroom.Completed(succeeded,lifetime.Elapsed.TotalSeconds); } smart.CompleteSync(succeeded); snapshot=null; nextProbe=lifetime.Elapsed.TotalSeconds; if(!exiting) RefreshUI(); }
        }
        private void OpenSettings() {
            if(exiting || dialogOpen) return;
            classroom.Invalidate(); CloseAutoBubble();
            gate.Cancel(); reminder.Invalidate(lifetime.Elapsed.TotalSeconds); CloseReminder(); smart.KeepVisible(false); CloseGoodbye(); RebuildBuddies(); dialogOpen=true; RefreshUI();
            try {
            using(var form=new SettingsForm(settings,Store.MachineStartupEnabled(),icon)) {
                if(WindowDialogs.ShowSettings(form,dashboard)!=DialogResult.OK) return;
                try {
                    if((!settings.AutoSync && form.AutoSync.Checked || !settings.ClassroomMode && form.Classroom.Checked) && MessageBox.Show(form,"教室模式會持續自動校正；登入自動同步則於下次登入生效。每次校正前會倒數，可能短暫閃爍。\n\n確定啟用？", "啟用開機自動同步",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes) return;
                    var next=form.ReadSettings(settings,DateTime.UtcNow);
                    if((next.AutoSync || next.ClassroomMode) && !form.Startup.Checked) { MessageBox.Show(form,"請先勾選登入時啟動小幫手，或關閉自動同步。","啟動設定"); return; }
                    bool reenable=!settings.RemindUnsynced && next.RemindUnsynced;
                    bool smartChanged=settings.SmartHide!=next.SmartHide;
                    bool classroomEnabled=!settings.ClassroomMode && next.ClassroomMode; Store.SaveStartupPreferences(next); settings=next; if(classroomEnabled) classroom.Resume(); wasPaused=RemindersPaused; helpersVisible=settings.ShowHelpers; if(reenable) reminder.EnableAgain();
                    if(smartChanged || !settings.SmartHide) smart.Reset();
                    gate.Cancel(); reminder.Invalidate(lifetime.Elapsed.TotalSeconds); message="設定已儲存；教室模式立即生效，登入自動同步於下次登入生效。"; RebuildBuddies(); RefreshUI();
                } catch(Exception e) { MessageBox.Show(form,"設定未完整儲存："+e.Message,"儲存失敗",MessageBoxButtons.OK,MessageBoxIcon.Warning); }
            }
            } finally { dialogOpen=false; nextProbe=lifetime.Elapsed.TotalSeconds; }
        }
        private void ToggleHelpers() {
            if(smart.Hidden || smart.GoodbyeAt.HasValue) { KeepHelpersVisible(); return; }
            helpersVisible=!helpersVisible; reminder.Invalidate(lifetime.Elapsed.TotalSeconds); CloseReminder();
            message=helpersVisible ? "豆豆回來了，隨時可以幫你管理螢幕。" : "這次暫時隱藏豆豆；下次啟動依設定重新顯示。";
            RebuildBuddies(); RefreshUI(); nextProbe=lifetime.Elapsed.TotalSeconds;
        }
        private void CancelAuto() { gate.Cancel(); classroom.Skip(); CloseAutoBubble(); reminder.Skip(); CloseReminder(); message="已停止本次自動校正；可手動同步或從系統匣恢復教室自動校正。"; Store.Log(message); RefreshUI(); }
        private void OpenLogs() { HoldVisible(false); try { Directory.CreateDirectory(Store.DirectoryPath); Process.Start(new ProcessStartInfo("explorer.exe","\""+Store.DirectoryPath+"\"") { UseShellExecute=true }); } catch(Exception e) { MessageBox.Show("無法開啟日誌資料夾："+e.Message); } }
        private void RequestExit() { if(busy) { MessageBox.Show("同步正在進行，請等待完成後再結束小幫手。","正在同步"); return; } ExitThread(); }
        protected override void ExitThreadCore() {
            exiting=true; timer.Stop(); timer.Dispose(); CloseAutoBubble(); CloseReminder(); CloseGoodbye(); tray.Visible=false; tray.Dispose();
            foreach(var b in buddies) b.Dispose(); if(dashboard!=null) dashboard.Dispose(); dispatcher.Dispose(); icon.Dispose(); base.ExitThreadCore();
        }
    }
    internal static class Program {
        public static EventWaitHandle OpenRequest;
        [STAThread] public static int Main(string[] args) {
            Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
            try {
                if(args.Length==2 && args[0]=="--export-assets") { Art.Export(args[1]); return 0; }
                if(args.Length==2 && args[0]=="--preview") { Preview(args[1]); return 0; }
                if(args.Length==2 && args[0]=="--self-test") { SelfTest(args[1]); return 0; }
                if(args.Length==2 && args[0]=="--enable-startup") {
                    var preferences=Store.Load(); preferences.UpgradeStartupDefaults();
                    preferences.StartAtLogin=true; preferences.ShowHelpers=true; preferences.RemindUnsynced=true;
                    Store.SaveStartupPreferences(preferences);
                    File.WriteAllText(args[1],"Startup="+(Store.MachineStartupEnabled() || Store.StartupEnabled())+"\nShowHelpers="+Store.Load().ShowHelpers+"\nAutoSync="+Store.Load().AutoSync+"\nExecutable="+Application.ExecutablePath,Encoding.UTF8); return 0;
                }
                if(args.Length==2 && args[0]=="--probe-test") {
                    var result=Worker.Run("-HelperStatus",20).GetAwaiter().GetResult();
                    if(result.Code!=0) throw new Exception(result.Error);
                    var state=new JavaScriptSerializer().Deserialize<Snapshot>(result.Output);
                    if(state==null || state.Modes==null) throw new Exception("Invalid status packet");
                    File.WriteAllText(args[1],state.Summary()+Environment.NewLine+state.Fingerprint(),Encoding.UTF8); return 0;
                }
                bool startup=args.Contains("--startup"), created;
                using(var mutex=new Mutex(true,@"Local\DisplaySync1080.Helper",out created)) {
                    using(OpenRequest=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\DisplaySync1080.Helper.Open")) {
                        if(!created) { if(!startup) OpenRequest.Set(); return 0; }
                        try { Application.Run(new HelperContext(startup,!startup && !args.Contains("--background"))); } finally { mutex.ReleaseMutex(); }
                    }
                }
                return 0;
            } catch(Exception e) {
                if(args.Length==2 && (args[0]=="--self-test" || args[0]=="--probe-test" || args[0]=="--preview" || args[0]=="--export-assets" || args[0]=="--enable-startup")) {
                    File.WriteAllText(args[1]+".error.txt",e.ToString()); return 1;
                }
                Store.Log(e.ToString()); if(!args.Contains("--startup")) MessageBox.Show("小幫手無法啟動："+e.Message,"螢幕豆豆"); return 1;
            }
        }
        private static void Preview(string directory) {
            Directory.CreateDirectory(directory);
            RenderBubblePreview(directory);
            using(var icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath)) {
                using(var panel=new Dashboard(()=>{},()=>{},()=>{},()=>{},()=>{},icon)) {
                    panel.RefreshState("2 個螢幕 · 尚未全部同步\n1920 × 1080 · 已儲存 125% 縮放","開機不打擾，等你準備好再同步。",false,false);
                    RenderPreview(panel, Path.Combine(directory,"helper-panel.png"));
                }
                string[] pages={"helper-settings","helper-appearance","helper-pause","helper-classroom"};
                for(int i=0;i<pages.Length;i++) {
                    using(var form=new SettingsForm(new Preferences(),false,icon)) {
                        form.Pages.SelectedIndex=i; RenderPreview(form,Path.Combine(directory,pages[i]+".png"));
                    }
                }
                using(var panel=new Dashboard(()=>{},()=>{},()=>{},()=>{},()=>{},icon,()=>{},()=>{},()=>{})) {
                    panel.RefreshState("2 個螢幕 · 同步顯示\n1920 × 1080 · 已儲存 125% 縮放","目前保持顯示；可按「恢復自動隱藏」重新倒數。",false,false,true,null,true);
                    RenderPreview(panel,Path.Combine(directory,"helper-resume-hide.png"));
                }
                using(var form=new ReminderBubble(()=>{},()=>{},()=>{},()=>{})) { RenderPreview(form,Path.Combine(directory,"helper-bubble.png")); }
                using(var form=new GoodbyeBubble(()=>{},()=>{})) { RenderPreview(form,Path.Combine(directory,"helper-goodbye.png")); }
                using(var form=new GoodbyeBubble(()=>{},()=>{},new Preferences(),true)) { RenderPreview(form,Path.Combine(directory,"helper-single-goodbye.png")); }
                using(var panel=new Dashboard(()=>{},()=>{},()=>{},()=>{},()=>{},icon,()=>{},()=>{})) {
                    panel.RefreshState("1 個螢幕 · 單螢幕\n1920 × 1080","",false,false,true,10,false,true);
                    RenderPreview(panel,Path.Combine(directory,"helper-single-countdown.png"));
                }
                using(var panel=new Dashboard(()=>{},()=>{},()=>{},()=>{},()=>{},icon,()=>{},()=>{})) {
                    panel.RefreshState("2 個螢幕 · 同步顯示\n1920 × 1080 · 已儲存 125% 縮放","",false,false,true,10);
                    RenderPreview(panel,Path.Combine(directory,"helper-countdown.png"));
                }
            }
        }
        private static void RenderBubblePreview(string directory) {
            using(var bitmap=new Bitmap(1000,610))
            using(var g=Graphics.FromImage(bitmap))
            using(var title=new Font("Microsoft JhengHei UI",22,FontStyle.Bold))
            using(var text=new Font("Microsoft JhengHei UI",11))
            using(var note=new Font("Microsoft JhengHei UI",10))
            using(var ink=new SolidBrush(Art.Ink)) {
                g.Clear(Art.Paper); g.SmoothingMode=SmoothingMode.AntiAlias;
                g.DrawString("透明泡泡豆豆",title,ink,24,23);
                g.DrawString("外側透明 · 豆豆清晰 · 滑鼠移入時外框微亮",text,ink,27,70);
                for(int row=0;row<2;row++) {
                    int top=110+row*236;
                    Color background=row==0 ? Color.FromArgb(22,32,44) : Color.FromArgb(240,245,242);
                    Color foreground=row==0 ? Color.FromArgb(218,238,232) : Art.Ink;
                    using(var path=Art.Round(new Rectangle(24,top,952,210),18))
                    using(var brush=new SolidBrush(background)) g.FillPath(brush,path);
                    using(var label=new SolidBrush(foreground))
                    using(var grid=new Pen(row==0 ? Color.FromArgb(35,49,61) : Color.FromArgb(224,234,227))) {
                        g.DrawString(row==0 ? "深色桌布" : "淺色桌布",text,label,45,top+17);
                        for(int x=176;x<960;x+=24) g.DrawLine(grid,x,top+42,x,top+165);
                        int[] sizes={48,76,128,76};
                        string[] labels={"48","76（預設）","128","76 · 滑鼠移入"};
                        for(int i=0;i<sizes.Length;i++) {
                            int center=260+i*190;
                            using(var bubble=Art.Bubble(sizes[i],false,i==3)) g.DrawImageUnscaled(bubble,center-sizes[i]/2,top+103-sizes[i]/2);
                            SizeF measure=g.MeasureString(labels[i],note);
                            g.DrawString(labels[i],note,label,center-measure.Width/2,top+177);
                        }
                    }
                }
                g.DrawString("依實際繪圖程式輸出；桌面會直接透過泡泡顯示。",note,ink,26,580);
                bitmap.Save(Path.Combine(directory,"helper-transparent-bubble.png"),ImageFormat.Png);
            }
            foreach(int size in new[] {48,76,128}) using(var bubble=Art.Bubble(size,false,false))
                bubble.Save(Path.Combine(directory,"bubble-"+size+".png"),ImageFormat.Png);
        }
        private static void RenderPreview(Form form, string path) {
            form.ShowInTaskbar=false; form.StartPosition=FormStartPosition.Manual; form.Location=new Point(-30000,-30000); form.Show();
            using(var b=new Bitmap(form.Width,form.Height)) { form.DrawToBitmap(b,new Rectangle(Point.Empty,b.Size)); b.Save(path); }
            form.AutoScaleMode=AutoScaleMode.None; form.Scale(new SizeF(1.5f,1.5f));
            using(var b=new Bitmap(form.Width,form.Height)) { form.DrawToBitmap(b,new Rectangle(Point.Empty,b.Size)); b.Save(Path.Combine(Path.GetDirectoryName(path),Path.GetFileNameWithoutExtension(path)+"-150.png")); }
            form.Hide();
        }
        [DllImport("user32.dll")] private static extern uint GetGuiResources(IntPtr process,uint flag);
        [DllImport("user32.dll",EntryPoint="GetWindowLongW")] private static extern int GetWindowStyle(IntPtr window,int index);
        private static void TestTransparentBuddy(Action<bool,string> check) {
            foreach(int size in new[] {48,76,96,128,152,256}) {
                using(var normal=Art.Bubble(size,false,false))
                using(var hover=Art.Bubble(size,false,true))
                using(var busy=Art.Bubble(size,true,false)) {
                    bool edges=true, premultiplied=true;
                    for(int i=0;i<size;i++) edges &= normal.GetPixel(i,0).A==0 && normal.GetPixel(i,size-1).A==0 && normal.GetPixel(0,i).A==0 && normal.GetPixel(size-1,i).A==0;
                    check(edges,"Bubble "+size+": all outer edges remain transparent");
                    check(normal.GetPixel(size/2,size/2).A==255 && busy.GetPixel(size/2,size/2).A==255,"Bubble "+size+": mascot stays opaque in idle and busy states");
                    Point film=new Point((int)(size*0.12),size/2);
                    int normalAlpha=normal.GetPixel(film.X,film.Y).A, hoverAlpha=hover.GetPixel(film.X,film.Y).A;
                    check(normalAlpha>0 && normalAlpha<50 && hoverAlpha>normalAlpha && hoverAlpha<70,"Bubble "+size+": faint film remains see-through and brightens on hover");
                    check(normal.GetPixel(size/2,size/2)==hover.GetPixel(size/2,size/2),"Bubble "+size+": hover does not fade the mascot");
                    var data=normal.LockBits(new Rectangle(0,0,size,size),ImageLockMode.ReadOnly,PixelFormat.Format32bppPArgb);
                    try {
                        var row=new byte[size*4];
                        for(int y=0;y<size;y++) {
                            Marshal.Copy(IntPtr.Add(data.Scan0,y*data.Stride),row,0,row.Length);
                            for(int x=0;x<row.Length;x+=4) premultiplied &= row[x]<=row[x+3] && row[x+1]<=row[x+3] && row[x+2]<=row[x+3];
                        }
                    } finally { normal.UnlockBits(data); }
                    check(premultiplied,"Bubble "+size+": native surface has valid premultiplied alpha without matte fringes");
                }
            }
            int clicks=0;
            using(var buddy=new BuddyForm(Screen.PrimaryScreen,p=>clicks++)) {
                buddy.Location=new Point(-30000,-30000); buddy.Show(); Application.DoEvents();
                check(buddy.SurfacePresented,"Native layered presentation succeeds on Windows");
                int style=GetWindowStyle(buddy.Handle,-20);
                check((style & 0x80000)!=0 && (style & 0x08000000)!=0 && (style & 0x20)==0 && !buddy.ShowInTaskbar && buddy.Region==null,"Layered buddy remains non-activating and clickable without an opaque circular region");
                check(!buddy.AcceptsPoint(new Point(0,0)) && !buddy.AcceptsPoint(new Point(-1,20)) && !buddy.AcceptsPoint(new Point(buddy.Width,20)) && buddy.AcceptsPoint(new Point(buddy.Width/2,buddy.Height/2)),"Transparent exterior and out-of-bounds points do not consume mascot actions");
                var mouseUp=typeof(BuddyForm).GetMethod("OnMouseUp",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic);
                mouseUp.Invoke(buddy,new object[] {new MouseEventArgs(MouseButtons.Left,1,0,0,0)});
                mouseUp.Invoke(buddy,new object[] {new MouseEventArgs(MouseButtons.Left,1,buddy.Width/2,buddy.Height/2,0)});
                mouseUp.Invoke(buddy,new object[] {new MouseEventArgs(MouseButtons.Right,1,buddy.Width/2,buddy.Height/2,0)});
                check(clicks==2,"Left and right mascot clicks open the panel once; transparent corner is ignored");
                var enter=typeof(BuddyForm).GetMethod("OnMouseEnter",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic);
                var leave=typeof(BuddyForm).GetMethod("OnMouseLeave",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic);
                enter.Invoke(buddy,new object[] {EventArgs.Empty}); leave.Invoke(buddy,new object[] {EventArgs.Empty});
                check(buddy.SurfacePresented,"Hover enter and leave refresh the native translucent surface");
                buddy.Hide(); buddy.Show(); Application.DoEvents();
                check(buddy.SurfacePresented,"Hide and show preserve native transparency");
                typeof(Control).GetMethod("RecreateHandle",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).Invoke(buddy,null);
                check(buddy.SurfacePresented,"Recreated Windows handle restores the alpha surface");
                for(int i=0;i<5;i++) {buddy.Busy=!buddy.Busy; buddy.Size=new Size(76+i,76+i);}
                uint before=GetGuiResources(Process.GetCurrentProcess().Handle,0);
                bool updated=true;
                for(int i=0;i<100;i++) {
                    int size=new[] {48,76,128,152,256}[i%5]; buddy.Size=new Size(size,size);
                    buddy.Busy=!buddy.Busy; buddy.Location=new Point(-30000-i,-30000);
                    updated &= buddy.SurfacePresented;
                }
                uint after=GetGuiResources(Process.GetCurrentProcess().Handle,0);
                check(updated,"Repeated resize, move, and busy changes keep native rendering operational");
                check(after<=before+4,"Repeated native surface uploads release GDI bitmaps and device contexts");
                buddy.Hide();
            }
        }
        private static void TestCompletionVisibility(Action<bool,string> check) {
            var state=new Snapshot {Scale125=true,Reliable=true,AvailableTargets=2,ActiveTargets=2,ActiveSources=1,IsClone=true,Desired=true,Modes=new[]{new Mode {DeviceName="A",Width=1920,Height=1080}}};
            var settings=new Preferences {AutoSync=true};
            var flow=new SmartHideGate();
            flow.Reset(); flow.KeepVisible(false); // Open the progress panel while a correction is running.
            check(flow.Pinned,"Opening progress temporarily holds the panel");
            flow.CompleteSync(true);
            check(!flow.Pinned && flow.CompletionPending,"Successful correction releases a temporary progress-panel hold");
            check(flow.Observe(state,0,true,flow.Allowed(false,true,false,false,false,false))=="goodbye","Verified correction completion starts shared countdown");
            flow.Observe(state,6,true,true);
            check(!flow.Advance(9.9,10) && flow.Advance(10,10),"Successful correction hides at configured deadline");
            check(!flow.CompletionPending,"Finishing countdown consumes completion permission");
            flow.KeepVisible(false);
            check(flow.Observe(state,20,true,true)=="idle","Reopening an already hidden panel still permits inspection");
            flow.Reset(); flow.KeepVisible(true); flow.CompleteSync(true);
            check(flow.Pinned && !flow.CompletionPending && flow.Observe(state,0,true,true)=="idle","Explicit stay-visible choice survives completion");
            flow.ResumeAutoHide();
            check(flow.Observe(state,1,true,true)=="goodbye","Resume auto-hide releases user hold after fresh verification");
            flow.Reset(); flow.KeepVisible(false); flow.CompleteSync(false);
            check(flow.SyncFailed && flow.Observe(state,0,true,true)=="idle","Partial correction failure retains its error panel even when clone topology is reached");
            flow.Reset(); flow.CompleteSync(true);
            check(!flow.SyncFailed && flow.Observe(state,0,true,true)=="goodbye","Successful retry clears failure hold");
            flow.Reset();
            check(!flow.Allowed(true,true,false,false,false,false),"Pause suppresses unsolicited background farewell");
            flow.KeepVisible(false); flow.CompleteSync(true);
            check(flow.Allowed(true,true,false,false,false,false),"Pause does not suppress explicit correction completion");
            check(flow.Observe(state,0,true,flow.Allowed(true,true,false,false,false,false))=="goodbye","Paused reminders still permit shared completion countdown");
            PausePolicy.Set(settings,60,DateTime.UtcNow);
            check(PollingPolicy.Delay(settings,false,false,false,false,true)==3,"Completion confirmation uses fast sampling while reminders are paused");
            check(PollingPolicy.Delay(settings,false,true,false,false)==3,"Paused completion countdown remains freshly verified");
            flow.Observe(state,6,true,true);
            check(flow.Advance(10,10),"Paused completion countdown reaches hidden state");
            var reminders=new ReminderGate(false);
            var unsynced=new Snapshot {Scale125=true,Reliable=true,AvailableTargets=2,ActiveTargets=2,ActiveSources=2,IsClone=false,Modes=state.Modes};
            check(!reminders.Watch(settings,unsynced,100),"Completion hiding does not re-enable paused unsynced reminders");
            flow.Reset(); flow.CompleteSync(true); flow.Observe(state,0,true,true); flow.CancelCompletion();
            check(!flow.Allowed(true,true,false,false,false,false) && !flow.Advance(12),"New explicit pause cancels an in-progress completion countdown");
            flow.Reset(); flow.CompleteSync(true);
            check(!flow.Allowed(false,true,true,false,false,false) && !flow.Allowed(false,true,false,true,false,false) && !flow.Allowed(false,true,false,false,false,true),"Busy, modal and fullscreen states still prevent premature hiding");
            flow.Observe(state,0,true,true); flow.Observe(state,3,true,false);
            check(!flow.GoodbyeAt.HasValue && flow.CompletionPending,"Temporary fullscreen suspension preserves completion intent");
            check(flow.Observe(state,10,true,true)=="goodbye" && !flow.Advance(15),"Leaving fullscreen starts a full new countdown");
            flow.Observe(null,16,true,true);
            check(!flow.GoodbyeAt.HasValue && !flow.Advance(30),"Missing post-completion status cancels hiding");
            flow.Reset(); flow.CompleteSync(true); flow.Observe(state,0,true,true);
            flow.Observe(unsynced,2,true,true);
            check(!flow.GoodbyeAt.HasValue && !flow.CompletionPending && !flow.Advance(12),"Losing synchronization cancels completion intent and hiding");
            var startup=new StartupGate(true); var preferences=new Preferences {AutoSync=true,StartupDelaySeconds=30,StableSeconds=5};
            flow.Reset(); flow.KeepVisible(false);
            startup.Observe(state,26,preferences);
            string action=startup.Observe(state,31,preferences);
            if(action=="already") flow.CompleteSync(true);
            check(action=="already" && flow.Observe(state,31,true,flow.Allowed(false,true,false,false,startup.Armed && !startup.Finished,false))=="goodbye","Already-correct startup completes and starts countdown in the same status cycle");
            flow.Reset(); flow.CompleteSync(true);
            check(flow.Observe(state,0,false,true)=="idle" && !flow.GoodbyeAt.HasValue,"Disabled smart hiding remains disabled after completion");
            int resume=0,stay=0;
            using(var icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath))
            using(var panel=new Dashboard(()=>{},()=>{},()=>{},()=>{},()=>{},icon,()=>{},()=>stay++,()=>resume++)) {
                panel.Location=new Point(-30000,-30000); panel.Show();
                panel.RefreshState("已同步","目前保持顯示",false,false,true,null,true);
                panel.Controls.OfType<Button>().Single(b=>b.Text=="恢復自動隱藏").PerformClick();
                check(resume==1 && stay==0,"Resume-hiding button invokes its own callback");
                panel.RefreshState("已同步","",false,false,true,10,true);
                panel.Controls.OfType<Button>().Single(b=>b.Text=="保持顯示").PerformClick();
                check(resume==1 && stay==1,"Countdown button remains stay-visible instead of resume");
                panel.Hide();
            }
        }
        private static void TestSingleScreenVisibility(Action<bool,string> check) {
            var single=new Snapshot {Scale125=true,Reliable=true,AvailableTargets=1,ActiveTargets=1,ActiveSources=1,IsClone=false,
                Modes=new[]{new Mode {DeviceName="A",Width=1920,Height=1080,Frequency=60}}};
            var extended=new Snapshot {Scale125=true,Reliable=true,AvailableTargets=2,ActiveTargets=2,ActiveSources=2,IsClone=false,Modes=single.Modes};
            var clone=new Snapshot {Scale125=true,Reliable=true,AvailableTargets=2,ActiveTargets=2,ActiveSources=1,IsClone=true,Modes=new[]{new Mode {DeviceName="A",Width=1920,Height=1080}}};
            var prefs=new Preferences {StableSeconds=5,HideCountdownSeconds=27,CheckIntervalSeconds=600};
            check(SmartHideGate.CanHide(single) && !SmartHideGate.Synced(single) && ManualSyncDecision.FromSnapshot(single)=="already",
                "Healthy single screen can hide and skip unnecessary manual correction");
            foreach(int stable in new[] {5,20,120}) {
                var flow=new SmartHideGate();
                for(int t=0;t<stable;t++) flow.Observe(single,t,true,true,stable);
                check(flow.Stabilizing && !flow.GoodbyeAt.HasValue && !flow.Advance(stable),
                    "Single screen remains visible for full configured stability: "+stable);
                check(PollingPolicy.Delay(prefs,flow.Hidden,flow.GoodbyeAt.HasValue,false,flow.Stabilizing)==3,
                    "Single-screen stability keeps sampling despite 600-second idle interval: "+stable);
                check(flow.Observe(single,stable,true,true,stable)=="goodbye" && !flow.Stabilizing,
                    "Stable single screen starts common countdown: "+stable);
                for(int t=stable+3;t<stable+27;t+=3) flow.Observe(single,t,true,true,stable);
                check(!flow.Advance(stable+26.9,27) && flow.Advance(stable+27,27),
                    "Single-screen farewell honors separate 27-second countdown: "+stable);
                check(flow.Observe(single,stable+627,true,true,stable)=="idle" && flow.Hidden &&
                    PollingPolicy.Delay(prefs,flow.Hidden,false,false,flow.Stabilizing)==600,
                    "Hidden single screen stays hidden and returns to configured idle checks: "+stable);
            }
            var gate=new SmartHideGate();
            gate.Observe(single,0,true,true,5); gate.Observe(single,4,true,true,5);
            single.Modes[0].Frequency=75;
            check(gate.Observe(single,5,true,true,5)=="idle" && !gate.GoodbyeAt.HasValue,
                "Single-screen refresh-rate change restarts stability");
            check(gate.Observe(single,10,true,true,5)=="goodbye","Changed single screen eventually stabilizes");
            single.Modes[0].Width=1280;
            check(gate.Observe(single,11,true,true,5)=="idle" && !gate.Advance(40,27),
                "Resolution change during goodbye cancels pending hiding");
            single.Modes[0].Width=1920;
            gate.Reset(); gate.Observe(single,0,true,true,5);
            check(gate.Observe(single,20,true,true,5)=="idle" && !gate.GoodbyeAt.HasValue,
                "Long sampling gap is not counted as single-screen stability");
            gate.Observe(single,25,true,true,5);
            check(!gate.Advance(52,27),"Stale single-screen countdown cannot hide surfaces");
            gate.Observe(null,26,true,true,5);
            check(!gate.GoodbyeAt.HasValue && !gate.Stabilizing,"Missing status clears single-screen stability and farewell");
            gate.Observe(single,27,true,true,5);
            single.Reliable=false; gate.Observe(single,30,true,true,5); single.Reliable=true;
            check(gate.Observe(single,32,true,true,5)=="idle" && !gate.GoodbyeAt.HasValue,
                "Unreliable data requires a fresh single-screen stable period");
            gate.Reset(); gate.Observe(single,0,true,true,5); gate.Observe(single,5,true,true,5);
            gate.Observe(single,6,true,false,5);
            check(!gate.GoodbyeAt.HasValue && gate.Observe(single,20,true,true,5)=="idle",
                "Leaving fullscreen or a blocking dialog rechecks single-screen stability");
            gate.Reset(); gate.Observe(single,0,true,true,5); gate.CancelGoodbye();
            check(gate.Observe(single,5,true,true,5)=="idle","Desktop-change notification resets single-screen stability before next probe");
            gate.Reset(); gate.Observe(single,0,true,true,5); gate.Observe(single,5,true,true,5);
            gate.KeepVisible();
            check(gate.Observe(single,8,true,true,5)=="idle" && !gate.Stabilizing && !gate.Advance(40,27),
                "Single-screen stay-visible choice cancels farewell");
            gate.ResumeAutoHide();
            check(gate.Observe(single,50,true,true,5)=="idle" && gate.Observe(single,55,true,true,5)=="goodbye",
                "Resume auto-hide rechecks single-screen stability and then counts down");
            gate.Reset(); gate.CompleteSync(false);
            check(gate.Observe(single,0,true,true,5)=="idle" && !gate.Stabilizing,
                "Failed correction still retains single-screen error panel");
            gate.Reset(); gate.CompleteSync(true); PausePolicy.Set(prefs,60,DateTime.UtcNow);
            gate.Observe(single,0,true,gate.Allowed(true,true,false,false,false,false),5);
            check(gate.Stabilizing && PollingPolicy.Delay(prefs,false,false,false,gate.Stabilizing,gate.CompletionPending)==3 &&
                gate.Observe(single,5,true,gate.Allowed(true,true,false,false,false,false),5)=="goodbye",
                "Explicit single-screen correction completes its hide flow while reminders are paused");
            gate.Reset();
            check(gate.Observe(single,0,true,gate.Allowed(true,true,false,false,false,false),5)=="idle" && !gate.Stabilizing,
                "Paused background single screen does not start unsolicited farewell");
            check(gate.Observe(single,0,false,true,5)=="idle" && !gate.Stabilizing,"Disabled smart hiding leaves single screen visible");
            single.ActiveTargets=0;
            check(!SmartHideGate.CanHide(single),"Connected but inactive single display cannot auto-hide");
            single.ActiveTargets=1; single.AvailableTargets=2;
            check(!SmartHideGate.CanHide(single),"One active display with a second connected display is not a single-screen hide case");
            single.AvailableTargets=1; single.ActiveSources=0;
            check(!SmartHideGate.CanHide(single),"Single screen without active source cannot auto-hide");
            single.ActiveSources=1; var modes=single.Modes; single.Modes=new Mode[0];
            check(!SmartHideGate.CanHide(single),"Single screen without readable mode cannot auto-hide");
            single.Modes=modes;
            gate.Reset(); gate.Observe(single,0,true,true,5); gate.Observe(single,5,true,true,5); gate.Advance(10,5);
            var reminder=new ReminderGate(false);
            check(!reminder.Observe(single,10,new Preferences {StableSeconds=5},false),"Hidden single screen never gets an unsynchronized bubble");
            check(gate.Observe(extended,20,true,true,5)=="show" && !gate.Hidden,"Connecting an unsynchronized second screen brings helper back");
            reminder.BeginNewEpisode(20);
            check(!reminder.Observe(extended,20,new Preferences {StableSeconds=5},false) &&
                reminder.Observe(extended,25,new Preferences {StableSeconds=5},false),
                "Reconnected second screen offers assistance only after fresh stable samples");
            gate.Reset(); gate.Observe(single,0,true,true,5); gate.Observe(single,5,true,true,5);
            check(gate.Observe(extended,6,true,true,5)=="idle" && !gate.Advance(32,27),
                "Connecting a second unsynchronized screen during single-screen farewell cancels hiding");
            gate.HideNow();
            check(gate.Observe(clone,30,true,true,5)=="idle" && gate.Hidden &&
                !ReminderGate.Eligible(clone),"Connecting an already-synchronized second screen leaves helper quietly hidden");
            check(gate.Observe(single,90,true,true,5)=="idle" && gate.Hidden,"Unplugging back to a healthy single screen does not flash a hidden helper");
            check(gate.Observe(single,91,false,true,5)=="show" && !gate.Hidden,"Disabling smart hide restores a hidden single-screen helper");
            using(var form=new GoodbyeBubble(()=>{},()=>{},prefs,true)) {
                check(form.Controls.OfType<Label>().Any(l=>l.Text=="單螢幕設定已符合！"),
                    "Single-screen farewell explains stability instead of claiming synchronization");
            }
            using(var icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath))
            using(var panel=new Dashboard(()=>{},()=>{},()=>{},()=>{},()=>{},icon)) {
                panel.RefreshState(single.Summary(),"",false,false,true,27,false,true);
                check(panel.Controls.OfType<Label>().Any(l=>l.Text=="單螢幕已穩定，27 秒後自動隱藏視窗與豆豆。"),
                    "Single-screen dashboard shows the shared countdown with correct wording");
            }
        }
        private static void TestDialogLifecycle(Action<bool,string> check) {
            using(var icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath))
            using(var panel=new Dashboard(()=>{},()=>{},()=>{},()=>{},()=>{},icon)) {
                check(WindowDialogs.LiveOwner(null)==null,"Tray settings can open before a dashboard has ever existed");
                check(WindowDialogs.LiveOwner(panel)==null && !panel.IsHandleCreated,
                    "Owner lookup does not create a hidden dashboard handle");
                panel.ShowInTaskbar=false; panel.Location=new Point(-30000,-30000); panel.Show();
                check(ReferenceEquals(WindowDialogs.LiveOwner(panel),panel),"Visible live dashboard remains the modal owner");
                panel.Hide();
                check(WindowDialogs.LiveOwner(panel)==null,"Automatically hidden dashboard is not used as dialog owner");
                panel.Show();
                Func<Form> delayedOwner=()=>WindowDialogs.LiveOwner(panel);
                panel.Close();
                check(panel.IsDisposed && delayedOwner()==null && !panel.IsHandleCreated,
                    "Closing dashboard while status is pending cannot resurrect it for the synchronization confirmation");
                for(int i=0;i<3;i++) {
                    using(var form=new SettingsForm(new Preferences(),false,icon)) {
                        bool shown=false; FormStartPosition start=FormStartPosition.Manual;
                        form.ShowInTaskbar=false;
                        form.Load+=(s,e)=>{ start=form.StartPosition; form.StartPosition=FormStartPosition.Manual; form.Location=new Point(-30000,-30000); };
                        form.Shown+=(s,e)=>{ shown=true; form.BeginInvoke((Action)(()=>form.DialogResult=DialogResult.Cancel)); };
                        check(WindowDialogs.ShowSettings(form,panel)==DialogResult.Cancel && shown && start==FormStartPosition.CenterScreen,
                            "Real settings dialog opens and cancels after dashboard close, attempt "+(i+1));
                    }
                }
                check(panel.IsDisposed && !panel.IsHandleCreated,"Repeated settings opens never recreate the disposed dashboard");
                using(var reopened=new Dashboard(()=>{},()=>{},()=>{},()=>{},()=>{},icon)) {
                    reopened.ShowInTaskbar=false; reopened.Location=new Point(-30000,-30000); reopened.Show();
                    using(var form=new SettingsForm(new Preferences(),false,icon)) {
                        Form observedOwner=null; FormStartPosition start=FormStartPosition.Manual;
                        form.ShowInTaskbar=false;
                        form.Load+=(s,e)=>{ start=form.StartPosition; form.StartPosition=FormStartPosition.Manual; form.Location=new Point(-30000,-30000); };
                        form.Shown+=(s,e)=>{ observedOwner=form.Owner; form.HideSeconds.Value=27; form.BeginInvoke((Action)(()=>form.DialogResult=DialogResult.OK)); };
                        check(WindowDialogs.ShowSettings(form,reopened)==DialogResult.OK &&
                            ReferenceEquals(observedOwner,reopened) && start==FormStartPosition.CenterParent,
                            "Reopened dashboard correctly owns settings and receives OK");
                        check(form.ReadSettings(new Preferences(),DateTime.UtcNow).HideCountdownSeconds==27 && !reopened.IsDisposed,
                            "Settings values remain readable and modal close leaves the dashboard usable");
                    }
                    reopened.Hide();
                    using(var form=new SettingsForm(new Preferences(),false,icon)) {
                        bool shown=false; FormStartPosition start=FormStartPosition.Manual;
                        form.ShowInTaskbar=false;
                        form.Load+=(s,e)=>{ start=form.StartPosition; form.StartPosition=FormStartPosition.Manual; form.Location=new Point(-30000,-30000); };
                        form.Shown+=(s,e)=>{ shown=true; form.BeginInvoke((Action)(()=>form.DialogResult=DialogResult.Cancel)); };
                        check(WindowDialogs.ShowSettings(form,reopened)==DialogResult.Cancel && shown &&
                            start==FormStartPosition.CenterScreen && !reopened.Visible,
                            "Tray settings opens after auto-hide without showing the old dashboard");
                    }
                }
                using(var form=new SettingsForm(new Preferences(),false,icon)) {
                    form.ShowInTaskbar=false;
                    form.Load+=(s,e)=>{ form.StartPosition=FormStartPosition.Manual; form.Location=new Point(-30000,-30000); };
                    form.Shown+=(s,e)=>form.BeginInvoke((Action)(()=>form.DialogResult=DialogResult.Cancel));
                    check(WindowDialogs.ShowSettings(form,null)==DialogResult.Cancel,"Tray settings opens with no dashboard reference");
                }
            }
        }
        private static void SelfTest(string path) {
            var lines=new List<string>();
            Action<bool,string> check=(ok,name)=>{ if(!ok) throw new Exception("FAIL: "+name); lines.Add("PASS: "+name); };
            var prefs=new Preferences(); check(!prefs.AutoSync,"Default auto sync is off");
            check(prefs.StartAtLogin && prefs.ShowHelpers,"Fresh install defaults to login startup and visible helpers");
            var legacy=new Preferences { ShowHelpers=false,StartAtLogin=false,StableSeconds=47,AutoSync=false };
            check(legacy.UpgradeStartupDefaults() && legacy.ShowHelpers && legacy.StartAtLogin,"Legacy hidden state migrates once to visible login helper");
            check(legacy.StableSeconds==47 && !legacy.AutoSync,"Startup migration preserves sync consent and wait settings");
            legacy.ShowHelpers=false; legacy.StartAtLogin=false;
            check(!legacy.UpgradeStartupDefaults() && !legacy.ShowHelpers && !legacy.StartAtLogin,"Explicit later opt-out is preserved across launches");
            string settingsTest=Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path)),"preferences-roundtrip.xml");
            Store.WritePreferences(settingsTest,legacy);
            var disk=Store.ReadPreferences(settingsTest);
            check(!disk.StartAtLogin && !disk.ShowHelpers && disk.SettingsVersion==1,"Disabled startup and display choices persist to disk");
            disk.StartAtLogin=true; disk.ShowHelpers=true; Store.WritePreferences(settingsTest,disk);
            var reopened=Store.ReadPreferences(settingsTest);
            check(reopened.StartAtLogin && reopened.ShowHelpers && reopened.StableSeconds==47,"Atomic overwrite restores visible startup preference");
            var synced=new Snapshot { Scale125=true,Reliable=true,AvailableTargets=2,ActiveTargets=2,ActiveSources=1,IsClone=true,Modes=new[]{new Mode { DeviceName="A",Width=1920,Height=1080 }} };
            var visibility=new SmartHideGate();
            check(visibility.Observe(synced,0,true,true)=="goodbye","All mirrored monitors trigger farewell");
            check(!visibility.Advance(9.9) && !visibility.Hidden,"Helper remains visible for full ten-second goodbye");
            check(visibility.Advance(10) && visibility.Hidden,"Helper hides after ten seconds");
            check(visibility.Observe(synced,65,true,true)=="idle" && visibility.Hidden,"Minute checks do not repeat farewell while synchronized");
            synced.IsClone=false; synced.ActiveSources=2;
            check(visibility.Observe(synced,125,true,true)=="show" && !visibility.Hidden,"Lost synchronization restores helper");
            check(visibility.Observe(synced,185,true,true)=="idle" && !visibility.Hidden,"Unsynchronized helper stays visible");
            synced.IsClone=true; synced.ActiveSources=1;
            visibility.Observe(synced,190,true,true); synced.AvailableTargets=1; synced.ActiveTargets=1;
            check(visibility.Observe(synced,192,true,true)=="idle" && !visibility.Advance(200),"Disconnecting to one monitor cancels farewell");
            synced.AvailableTargets=2; synced.ActiveTargets=2;
            visibility.Observe(synced,210,true,true); visibility.KeepVisible();
            check(visibility.Observe(synced,220,true,true)=="idle" && !visibility.Hidden,"Stay-on-desktop overrides smart hiding for current episode");
            synced.IsClone=false; visibility.Observe(synced,225,true,true); synced.IsClone=true;
            check(visibility.Observe(synced,230,true,true)=="goodbye","New sync episode re-enables smart hiding");
            visibility.Advance(240);
            check(visibility.Observe(synced,245,false,true)=="show","Turning smart hiding off restores helper");
            check(visibility.Observe(synced,250,true,false)=="idle","Fullscreen and modal operations postpone goodbye");
            synced.ActiveTargets=1;
            check(visibility.Observe(synced,260,true,true)=="idle","Partially active mirrored displays do not qualify");
            synced.ActiveTargets=2; visibility.Observe(synced,270,true,true);
            check(!visibility.Advance(290),"Stale sample does not hide helper");
            synced.Reliable=false;
            check(visibility.Observe(synced,291,true,true)=="idle" && !visibility.GoodbyeAt.HasValue,"Unreliable data cancels goodbye");
            var episode=new ReminderGate(false); episode.Skip(false); episode.BeginNewEpisode(0);
            check(!episode.Skipped,"A successful correction does not suppress future unsynced assistance");
            episode.Skip(); episode.BeginNewEpisode(10);
            check(episode.Skipped,"Explicit session skip survives later smart-hide episodes");
            var reopenedGate=new SmartHideGate(); reopenedGate.HideNow(); reopenedGate.KeepVisible();
            synced.Reliable=true; synced.IsClone=true;
            check(reopenedGate.Observe(synced,300,true,true)=="idle" && !reopenedGate.Hidden,"User-reopened panel is not immediately hidden again");
            reopenedGate.Reset();
            check(reopenedGate.Observe(synced,310,true,true)=="goodbye","New synchronization work re-arms completion countdown");
            disk.SmartHide=false; Store.WritePreferences(settingsTest,disk);
            check(!Store.ReadPreferences(settingsTest).SmartHide,"Smart-hide setting persists to disk");
            synced.Reliable=true; synced.IsClone=true; synced.ActiveTargets=2;
            check(ManualSyncDecision.FromSnapshot(synced)=="already","Correct cloned displays skip correction");
            foreach(var mode in new[] {new Mode {Width=1280,Height=720},new Mode {Width=1920,Height=1200},new Mode {Width=2560,Height=1080}}) {
                synced.Modes=new[]{mode};
                check(ManualSyncDecision.FromSnapshot(synced)=="apply", "Cloned wrong resolution requires correction: "+mode.Width+"x"+mode.Height);
                check(ReminderGate.Eligible(synced) && !SmartHideGate.CanHide(synced), "Wrong resolution enables reminder and prevents hiding");
                var resolutionGate=new SmartHideGate(); resolutionGate.HideNow();
                check(resolutionGate.Observe(synced,0,true,true)=="show", "Resolution drift restores hidden helper");
                resolutionGate=new SmartHideGate();
                synced.Modes=new[]{new Mode {Width=1920,Height=1080}};
                resolutionGate.Observe(synced,0,true,true);
                synced.Modes=new[]{mode}; resolutionGate.Observe(synced,1,true,true);
                check(!resolutionGate.Advance(20), "Resolution drift cancels pending hide countdown");
            }
            synced.Modes=new[]{new Mode {Width=1920,Height=1080},new Mode {Width=1280,Height=720}};
            check(!SmartHideGate.Synced(synced), "Every reported source must be 1080p");
            synced.Modes=new Mode[0];
            check(!SmartHideGate.Synced(synced) && ManualSyncDecision.FromSnapshot(synced)=="unknown", "Missing modes never claim success");
            synced.Modes=new[]{new Mode {DeviceName="A",Width=1920,Height=1080}};
            synced.IsClone=false;
            check(ManualSyncDecision.FromSnapshot(synced)=="apply","Unsynchronized displays go directly to correction");
            synced.IsClone=true; synced.ActiveTargets=1;
            check(ManualSyncDecision.FromSnapshot(synced)=="apply","Partially active clone still requires correction");
            synced.Reliable=false;
            check(ManualSyncDecision.FromSnapshot(synced)=="unknown","Unreliable read never claims synchronization or starts correction");
            check(ManualSyncDecision.FromSnapshot(null)=="unknown","Missing read does not start correction");
            visibility.HideNow(); check(visibility.Hidden && !visibility.GoodbyeAt.HasValue,"User-approved hiding takes effect without goodbye countdown");
            var s=new Snapshot { Scale125=true,Reliable=true,AvailableTargets=2,ActiveTargets=2,ActiveSources=2,Modes=new[]{new Mode { DeviceName="A",Width=1920,Height=1080,Frequency=60}} };
            var gate=new StartupGate(false); prefs.AutoSync=true; check(gate.Observe(s,200,prefs)=="idle","Manual launch never auto syncs");
            gate=new StartupGate(true); check(gate.Observe(s,100,prefs)=="waiting","Startup delay respected");
            check(gate.Observe(s,120,prefs)=="countdown","Stable display starts cancellable countdown");
            gate.Cancel(); check(gate.Observe(s,140,prefs)=="idle","Cancel prevents automatic correction");
            gate=new StartupGate(true); gate.Observe(s,100,prefs); gate.Observe(s,120,prefs); s.ActiveSources=1;
            check(gate.Observe(s,125,prefs)=="waiting","Topology change resets countdown");
            check(gate.Observe(s,145,prefs)=="countdown","New topology must stabilize");
            check(gate.Observe(s,160,prefs)=="apply","One automatic correction after countdown");
            check(gate.Observe(s,165,prefs)=="idle","No repeated correction after failure or completion");
            gate=new StartupGate(true); check(gate.Observe(s,361,prefs)=="expired","Startup waiting is bounded");
            gate=new StartupGate(true); gate.Observe(s,100,prefs); s.Desired=true; check(gate.Observe(s,120,prefs)=="already","Already-correct display is left untouched");
            gate=new StartupGate(true); s.Desired=false; gate.Observe(s,100,prefs); check(gate.Observe(s,140,prefs)=="waiting","Sampling gaps do not count as stable time");
            s.Reliable=false; check(gate.Observe(s,160,prefs)=="waiting","Unreliable display data never triggers correction");
            s.Reliable=true; s.Modes=new Mode[0]; check(gate.Observe(s,180,prefs)=="waiting","Empty display modes never trigger correction");
            using(var ms=new MemoryStream()) { new XmlSerializer(typeof(Preferences)).Serialize(ms,prefs); ms.Position=0; check(((Preferences)new XmlSerializer(typeof(Preferences)).Deserialize(ms)).AutoSync,"Preferences round trip"); }
            var rp=new Preferences { StableSeconds=5 };
            var rs=new Snapshot { Scale125=true,Reliable=true,AvailableTargets=2,ActiveTargets=2,ActiveSources=2,Modes=new[]{new Mode { DeviceName="A",Width=1920,Height=1080 }} };
            var reminder=new ReminderGate(false);
            check(!reminder.Observe(rs,0,rp,false) && !reminder.Observe(rs,4,rp,false),"Reminder waits for configured stable seconds");
            check(reminder.Observe(rs,5,rp,false),"Reminder appears after stable duration");
            check(!reminder.Observe(rs,8,rp,false),"Only one bubble per pending decision");
            check(!reminder.Observe(rs,68,rp,false) && reminder.Pending,"Minute polling preserves an existing unanswered bubble");
            reminder.Snooze(68);
            check(!reminder.Observe(rs,667,rp,false),"Snooze suppresses reminders for ten minutes");
            reminder.Observe(rs,668,rp,false);
            check(reminder.Observe(rs,673,rp,false),"Snoozed reminder rechecks stability before returning");
            reminder.Skip(); check(!reminder.Observe(rs,680,rp,false),"Session skip prevents repeated reminders");
            reminder=new ReminderGate(false); reminder.Observe(rs,0,rp,false); rs.ActiveSources=1;
            check(!reminder.Observe(rs,5,rp,false),"Topology changes restart reminder stability");
            rs.IsClone=true; rs.ActiveSources=1;
            check(!reminder.Observe(rs,10,rp,false) && !reminder.Pending,"Correct clone closes pending reminder");
            rs.IsClone=false; reminder=new ReminderGate(false); reminder.Observe(rs,0,rp,false);
            check(!reminder.Observe(rs,5,rp,true),"Fullscreen or modal UI postpones reminders");
            check(!reminder.Observe(rs,6,rp,false) && reminder.Observe(rs,11,rp,false),"Leaving fullscreen requires a fresh stable period");
            reminder=new ReminderGate(true); reminder.Observe(rs,110,rp,false);
            check(!reminder.Observe(rs,115,rp,false) && reminder.Observe(rs,120,rp,false),"Startup reminders also respect login delay");
            rp.RemindUnsynced=false; check(!reminder.Observe(rs,130,rp,false) && !reminder.Pending,"Disabled reminders close pending bubble");
            rp.RemindUnsynced=true; rp.ShowHelpers=false;
            check(!reminder.Observe(rs,135,rp,false),"Hidden helpers do not raise bubbles");
            rp.ShowHelpers=true; rs.Reliable=false;
            check(!reminder.Observe(rs,140,rp,false),"Unreliable data does not raise reminders");
            rs.Reliable=true; rs.AvailableTargets=1;
            check(!reminder.Observe(rs,145,rp,false),"Single screen does not raise reminders");
            rp.StableSeconds=999; rp.Normalize(); check(rp.StableSeconds==120,"Stable duration upper bound enforced");
            rp.StableSeconds=0; rp.Normalize(); check(rp.StableSeconds==5,"Stable duration lower bound enforced");
            using(var old=new StringReader("<Preferences><AutoSync>false</AutoSync><StableSeconds>20</StableSeconds></Preferences>")) {
                var migrated=(Preferences)new XmlSerializer(typeof(Preferences)).Deserialize(old);
                check(migrated.RemindUnsynced && migrated.StableSeconds==20,"Old settings retain stability and get reminder default");
            }
            int bubbleSync=0, bubbleLater=0, bubbleSkip=0;
            using(var form=new ReminderBubble(()=>bubbleSync++,()=>bubbleLater++,()=>bubbleSkip++,()=>{})) {
                form.Location=new Point(-30000,-30000); form.Show();
                foreach(var b in form.Controls.OfType<Button>()) b.PerformClick();
                check(bubbleSync==1 && bubbleLater==1 && bubbleSkip==1,"Bubble choices invoke their distinct callbacks once"); form.Hide();
            }
            using(var icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath))
            using(var form=new SettingsForm(new Preferences { StableSeconds=47 },false,icon)) {
                check(form.Stable.Value==47 && form.Stable.Enabled,"Configured stable duration is editable in settings");
            }
            // Control wiring is tested with inert callbacks, never real display operations.
            int hideActions=0, stayActions=0;
            using(var icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath))
            using(var panel=new Dashboard(()=>{},()=>{},()=>{},()=>{},()=>{},icon,()=>hideActions++,()=>stayActions++)) {
                panel.ShowInTaskbar=false; panel.Location=new Point(-30000,-30000); panel.Show();
                panel.RefreshState("已同步","",false,false,true,27);
                check(panel.Controls.OfType<Label>().Any(l=>l.Text.Contains("27 秒後自動隱藏")),"Management window shows remaining countdown");
                panel.Controls.OfType<Button>().First(b=>b.Text=="立即隱藏").PerformClick();
                panel.Controls.OfType<Button>().First(b=>b.Text=="保持顯示").PerformClick();
                check(hideActions==1 && stayActions==1,"Countdown buttons invoke hide-all and stay-visible actions");
                panel.RefreshState("已同步","保持顯示",false,false);
                check(!panel.Controls.OfType<Button>().Any(b=>b.Text=="保持顯示"),"Canceling countdown restores normal controls");
                panel.Hide();
            }
            using(var icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath))
            using(var panel=new Dashboard(()=>{lines.Add("CALLBACK: sync");},()=>{},()=>{},()=>{},()=>{},icon)) {
                panel.ShowInTaskbar=false; panel.Location=new Point(-30000,-30000); panel.Show();
                var button=panel.Controls.OfType<Button>().First(b=>b.Text=="立即同步螢幕");
                panel.RefreshState("test","busy",true,false);
                check(!button.Enabled,"Sync control is disabled while correction is active");
                panel.RefreshState("test","ready",false,true,false);
                check(panel.Controls.OfType<Button>().Any(b=>b.Text=="顯示浮動小幫手"),"Hidden mascot can be restored from the dashboard");
                button.PerformClick(); check(lines.Contains("CALLBACK: sync"),"Sync button reaches manual sync callback");
                panel.Hide();
            }
            var defaults=new Preferences();
            check(defaults.BuddySize==76 && defaults.BuddyCorner==0 && defaults.HideCountdownSeconds==10 && defaults.CheckIntervalSeconds==60,"New settings preserve existing size, corner, countdown and interval defaults");
            using(var old=new StringReader("<Preferences><SettingsVersion>1</SettingsVersion><ShowHelpers>false</ShowHelpers><StableSeconds>47</StableSeconds></Preferences>")) {
                var migrated=(Preferences)new XmlSerializer(typeof(Preferences)).Deserialize(old);
                check(migrated.BuddySize==76 && migrated.BuddyCorner==0 && migrated.HideCountdownSeconds==10 && migrated.CheckIntervalSeconds==60 && migrated.RemindersPausedUntilUtcTicks==0 && !migrated.ShowHelpers && migrated.StableSeconds==47,"Old XML gets new defaults without changing explicit preferences");
            }
            var limits=new Preferences { BuddySize=-1,BuddyCorner=-1,HideCountdownSeconds=-1,CheckIntervalSeconds=-1,RemindersPausedUntilUtcTicks=-1 };
            limits.Normalize();
            check(limits.BuddySize==48 && limits.BuddyCorner==0 && limits.HideCountdownSeconds==3 && limits.CheckIntervalSeconds==10 && limits.RemindersPausedUntilUtcTicks==0,"Invalid low settings are clamped safely");
            limits.BuddySize=int.MaxValue; limits.BuddyCorner=10; limits.HideCountdownSeconds=99; limits.CheckIntervalSeconds=999; limits.RemindersPausedUntilUtcTicks=long.MaxValue; limits.Normalize();
            check(limits.BuddySize==128 && limits.BuddyCorner==3 && limits.HideCountdownSeconds==60 && limits.CheckIntervalSeconds==600 && limits.RemindersPausedUntilUtcTicks==DateTime.MaxValue.Ticks,"Invalid high settings are clamped safely");
            DateTime utc=DateTime.UtcNow;
            var customized=new Preferences { SettingsVersion=1,BuddySize=104,BuddyCorner=3,HideCountdownSeconds=27,CheckIntervalSeconds=137 };
            PausePolicy.Set(customized,60,utc); Store.WritePreferences(settingsTest,customized);
            var saved=Store.ReadPreferences(settingsTest);
            check(saved.BuddySize==104 && saved.BuddyCorner==3 && saved.HideCountdownSeconds==27 && saved.CheckIntervalSeconds==137 && saved.RemindersPausedUntilUtcTicks==utc.AddHours(1).Ticks,"All personalization settings and pause deadline survive disk reload");
            check(PausePolicy.Active(saved,utc.AddMinutes(59)) && !PausePolicy.Active(saved,utc.AddHours(1)),"Pause lasts until the exact saved deadline across restart");
            foreach(int minutes in new[] {15,60,480}) {
                PausePolicy.Set(saved,minutes,utc);
                check(saved.RemindersPausedUntilUtcTicks==utc.AddMinutes(minutes).Ticks,"Pause duration maps correctly: "+minutes+" minutes");
            }
            PausePolicy.Set(saved,0,utc);
            check(!PausePolicy.Active(saved,utc) && saved.RemindersPausedUntilUtcTicks==0,"Resume clears saved pause");
            var area=new Rectangle(-1920,0,1920,1040);
            foreach(int corner in new[] {0,1,2,3}) {
                foreach(float scale in new[] {1f,1.25f,1.5f,2f}) {
                    var placement=new Preferences { BuddySize=128,BuddyCorner=corner };
                    Rectangle buddy=Placement.BuddyBounds(area,placement.BuddySize,corner,scale);
                    var size=new Size((int)(392*scale),(int)(234*scale));
                    Rectangle popup=new Rectangle(Placement.BubblePoint(area,size,placement,scale),size);
                    bool left=corner==1 || corner==3, top=corner>=2; int margin=(int)(18*scale);
                    check(area.Contains(buddy) && area.Contains(popup) && !buddy.IntersectsWith(popup) &&
                        (left ? buddy.Left==area.Left+margin : buddy.Right==area.Right-margin) &&
                        (top ? buddy.Top==area.Top+margin : buddy.Bottom==area.Bottom-margin),
                        "Corner "+corner+" at scale "+scale+" keeps mascot and bubble within negative-origin work area");
                }
            }
            var portrait=new Rectangle(0,-1920,1080,1880);
            var portraitBuddy=Placement.BuddyBounds(portrait,48,2,1.5f);
            check(portrait.Contains(portraitBuddy) && portraitBuddy.Width==72,"Minimum size respects portrait display, negative Y, and DPI");
            check(Placement.BuddyBounds(area,48,0,1f).Width==48 && Placement.BuddyBounds(area,128,0,1f).Width==128,"Both mascot size endpoints are applied");
            synced.Reliable=true; synced.IsClone=true; synced.ActiveTargets=2; synced.AvailableTargets=2;
            foreach(int seconds in new[] {3,27,60}) {
                var customGate=new SmartHideGate(); customGate.Observe(synced,0,true,true);
                for(int tick=3;tick<seconds;tick+=3) customGate.Observe(synced,tick,true,true);
                check(!customGate.Advance(seconds-0.1,seconds) && customGate.Advance(seconds,seconds),"Custom countdown hides at configured second: "+seconds);
            }
            var paused=new Preferences { StableSeconds=5,CheckIntervalSeconds=137,AutoSync=true };
            PausePolicy.Set(paused,60,utc);
            rs.AvailableTargets=2; rs.ActiveTargets=2; rs.IsClone=false;
            var pausedReminder=new ReminderGate(false);
            check(!pausedReminder.Observe(rs,0,paused,false) && !pausedReminder.Observe(rs,5,paused,false),"Pause policy blocks reminder even when caller has no other blocker");
            var pausedStartup=new StartupGate(true);
            check(pausedStartup.Observe(rs,200,paused)=="idle" && pausedStartup.Finished,"Pause cancels pending startup correction");
            PausePolicy.Set(paused,0,utc);
            check(pausedStartup.Observe(rs,220,paused)=="idle","Resume does not replay canceled startup correction");
            check(!pausedReminder.Observe(rs,6,paused,false) && pausedReminder.Observe(rs,11,paused,false),"Resume waits for fresh stable samples before reminder");
            paused.RemindersPausedUntilUtcTicks=utc.AddSeconds(-1).Ticks;
            check(!PausePolicy.Active(paused,utc),"Expired deadline does not suppress reminders");
            pausedReminder.Skip(); PausePolicy.Set(paused,0,utc);
            check(!pausedReminder.Watch(paused,rs,20),"Pause resume preserves explicit session skip");
            check(PollingPolicy.Delay(paused,true,false,false,false)==137 && PollingPolicy.Delay(paused,false,false,false,false)==137,"Configured interval applies when hidden or idle");
            check(PollingPolicy.Delay(paused,false,true,false,false)==3 && PollingPolicy.Delay(paused,false,false,false,true)==3 && PollingPolicy.Delay(paused,false,false,true,false)==3,"Countdown and stability sampling remain responsive with long check interval");
            PausePolicy.Set(paused,60,utc);
            check(PollingPolicy.Delay(paused,false,false,true,true)==137,"Paused background reminder uses configured interval without completion countdown");
            using(var icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath))
            using(var form=new SettingsForm(customized,false,icon)) {
                check(form.BuddySize.Value==104 && form.Corner.SelectedIndex==3 && form.HideSeconds.Value==27 && form.PollSeconds.Value==137,"Saved appearance and timing populate settings controls");
                form.BuddySize.Value=48; form.Corner.SelectedIndex=1; form.HideSeconds.Value=3; form.PollSeconds.Value=600;
                var unchangedPause=form.ReadSettings(customized,utc);
                check(unchangedPause.RemindersPausedUntilUtcTicks==customized.RemindersPausedUntilUtcTicks,"Editing appearance preserves existing pause deadline");
                check(unchangedPause.BuddySize==48 && unchangedPause.BuddyCorner==1 && unchangedPause.HideCountdownSeconds==3 && unchangedPause.CheckIntervalSeconds==600,"Settings save reads every personalization control");
                check(customized.BuddySize==104 && customized.BuddyCorner==3,"Uncommitted form edits do not change live preferences");
                for(int choice=1;choice<=4;choice++) {
                    form.PauseChoice.SelectedIndex=choice;
                    long expected=choice==1 ? 0 : utc.AddMinutes(new[] {0,0,15,60,480}[choice]).Ticks;
                    check(form.ReadSettings(customized,utc).RemindersPausedUntilUtcTicks==expected,"Settings pause action maps correctly: "+choice);
                }
            }
            using(var form=new GoodbyeBubble(()=>{},()=>{},new Preferences {HideCountdownSeconds=27,CheckIntervalSeconds=137})) {
                check(form.Controls.OfType<Label>().Any(l=>l.Text.Contains("27 秒")) && form.Controls.OfType<Label>().Any(l=>l.Text.Contains("137 秒")),"Goodbye bubble describes configured countdown and polling interval");
            }
            TestCompletionVisibility(check); TestSingleScreenVisibility(check); TestDialogLifecycle(check); TestTransparentBuddy(check); File.WriteAllLines(path,lines.ToArray(),Encoding.UTF8);
        }
    }
}
