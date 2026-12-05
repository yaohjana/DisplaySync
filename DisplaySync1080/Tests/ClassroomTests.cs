using System;
using System.IO;
using System.Drawing;
using System.Windows.Forms;
using DisplaySyncHelper;
public static class ClassroomTests {
 static int count;
 static void Check(bool ok,string name) { if(!ok) throw new Exception("FAIL: "+name); Console.WriteLine("PASS: "+name); count++; }
 static Snapshot State(int targets,bool clone,int width=1920,int height=1080,bool scale=true) {
  var s=new Snapshot {Reliable=true,AvailableTargets=targets,ActiveTargets=targets,ActiveSources=clone?1:targets,IsClone=clone,Scale125=scale,Modes=new[]{new Mode {DeviceName="test",Width=width,Height=height,Frequency=60}}};s.Desired=s.MeetsTarget;return s;
 }
 static string Sample(ClassroomGate g,Snapshot s,Preferences p,int first,int last,bool blocked=false) {
  string result="";for(int t=first;t<=last;t+=3) {result=g.Observe(s,t,p,blocked);if(result=="apply") return result;}return result;
 }
 [STAThread] public static int Main(string[] args) {
  var p=new Preferences {ClassroomMode=true,StableSeconds=20,StartupDelaySeconds=30};
  var singleBad=State(1,false,1280,720);var singleGood=State(1,false);var bad=State(2,true,1280,720);var good=State(2,true);var extended=State(2,false);
  Check(!SmartHideGate.CanHide(singleBad)&&ReminderGate.Eligible(singleBad),"Single wrong resolution remains visible and eligible for reminder");
  Check(ManualSyncDecision.FromSnapshot(singleBad)=="apply"&&ManualSyncDecision.FromSnapshot(singleGood)=="already","Single manual decision matches completion target");
  var scale=State(2,true,1920,1080,false);
  Check(!SmartHideGate.CanHide(scale)&&ReminderGate.Eligible(scale)&&ManualSyncDecision.FromSnapshot(scale)=="apply","Scale-only mismatch uses same target for manual, hide and reminder");
  var g=new ClassroomGate();
  Check(Sample(g,singleBad,p,0,27)=="waiting"&&!g.CountdownAt.HasValue,"Login wait respected");
  Check(Sample(g,singleBad,p,30,42)=="countdown","15-second visible countdown reserved");
  Check(g.Observe(singleBad,45,p,false)=="apply","Single wrong resolution automatically corrected");g.Completed(true,50);
  Check(Sample(g,singleGood,p,51,75)=="healthy","Healthy single causes no extra correction");
  Check(Sample(g,extended,p,600,636)=="apply","Late television starts fresh correction after successful boot");g.Completed(true,640);
  Check(Sample(g,good,p,642,666)=="healthy","Correct clone remains untouched");
  Check(Sample(g,bad,p,1200,1236)=="apply","Later cloned wrong resolution automatically corrected");g.Completed(true,1240);
  Check(Sample(g,good,p,1242,1266)=="healthy","Success observed before next episode");
  Check(g.Observe(extended,1300,p,false)=="limited","At most three auto attempts per 30 minutes across reconnects");
  Check(Sample(g,extended,p,1850,1886)=="apply","Rolling budget recovers after oldest attempt expires");
  g=new ClassroomGate();Check(Sample(g,bad,p,0,45)=="apply","First failure attempt dispatched");g.Completed(false,50);
  Check(Sample(g,bad,p,51,108)=="waiting","Failure cooldown is at least 60 seconds");
  Check(Sample(g,bad,p,111,126)=="apply","One retry follows fresh countdown");g.Completed(false,130);
  Check(Sample(g,bad,p,132,300)=="failed"&&g.Exhausted,"Two consecutive failures latch automation off");
  Check(Sample(g,extended,p,303,600)=="failed","Cable churn cannot bypass failure limit");
  g.Resume();Check(Sample(g,bad,p,603,639)=="apply","Explicit resume permits retry while preserving rolling budget");
  g=new ClassroomGate();Sample(g,bad,p,0,36);
  Check(Sample(g,bad,p,39,900,true)=="idle"&&!g.CountdownAt.HasValue,"Fullscreen cancels countdown and prevents changes indefinitely");
  Check(Sample(g,bad,p,903,921)=="waiting","Exiting fullscreen requires fresh stability");
  Check(Sample(g,bad,p,924,939)=="apply","Late correction resumes after fullscreen with fresh countdown");
  var boot=new StartupGate(true);p.AutoSync=true;
  Check(boot.Observe(bad,30,p,true)=="waiting"&&!boot.CountdownAt.HasValue,"Legacy startup respects fullscreen guard");
  g=new ClassroomGate();Sample(g,bad,p,0,36);g.Skip();
  Check(Sample(g,extended,p,600,900)=="idle","Skip persists through reconnect");
  g.ManualSucceeded();g.Completed(true,901);
  Check(g.Skipped&&g.Observe(bad,902,p,false)=="idle","Manual success does not undo explicit automatic skip");
  g.Resume();Check(Sample(g,extended,p,963,999)=="apply","Resume explicitly re-enables classroom automation");
  g=new ClassroomGate();Sample(g,bad,p,0,36);p.RemindersPausedUntilUtcTicks=DateTime.UtcNow.AddMinutes(1).Ticks;
  Check(g.Observe(bad,39,p,false)=="idle"&&!g.CountdownAt.HasValue,"Pause cancels countdown");p.RemindersPausedUntilUtcTicks=0;
  Check(Sample(g,bad,p,42,60)=="waiting","Resume from pause requires fresh stability");
  g=new ClassroomGate();Sample(g,bad,p,0,36);bad.Reliable=false;
  Check(g.Observe(bad,39,p,false)=="idle"&&!g.CountdownAt.HasValue,"Unreliable status cancels pending correction");bad.Reliable=true;
  Check(g.Observe(bad,42,p,false)=="waiting","Recovered status starts new stability period");
  g=new ClassroomGate();Sample(g,bad,p,0,36);
  Check(g.Observe(bad,90,p,false)=="waiting"&&!g.CountdownAt.HasValue,"Long sample gap invalidates countdown");
  p.ClassroomMode=false;Check(Sample(new ClassroomGate(),bad,p,0,150)=="idle","Ordinary profile never enables automatic classroom changes");p.ClassroomMode=true;
  g=new ClassroomGate();Check(Sample(g,singleGood,p,0,150)=="healthy","TV powered off with healthy monitor is left alone");
  Check(Sample(g,good,p,600,750)=="healthy","TV returns already correct without unnecessary reapply");
  string profile=Path.GetFullPath(args[0]);var prefs=Store.ApplyClassroomDefaults(new Preferences(),profile);
  Check(prefs.ClassroomMode&&prefs.StartAtLogin&&prefs.ClassroomProfileVersion==1,"Deployment baseline enables classroom mode for new user");
  prefs.ClassroomMode=false;Check(!Store.ApplyClassroomDefaults(prefs,profile).ClassroomMode,"Acknowledged user opt-out survives restart");
  Check(Store.ApplyClassroomDefaults(new Preferences(),profile).ClassroomMode,"Restored old or absent preferences reapply deployment baseline");
  string roundtrip=Path.Combine(Path.GetFullPath(args[1]),"classroom-settings.xml");Store.WritePreferences(roundtrip,prefs);
  Check(Store.ReadPreferences(roundtrip).ClassroomProfileVersion==1&&!Store.ReadPreferences(roundtrip).ClassroomMode,"Profile acknowledgment persists atomically");
  Application.EnableVisualStyles();
  Check(Native.CoversScreen(new Rectangle(-1920,0,1920,1080),new Rectangle(-1920,0,1920,1080)),"Fullscreen geometry handles secondary monitor with negative coordinates");
  Check(!Native.CoversScreen(new Rectangle(0,0,1920,1040),new Rectangle(0,0,1920,1080)),"Ordinary maximized work area is not fullscreen");
  using(var icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath)) using(var form=new SettingsForm(p,false,icon)) {
   Check(form.Classroom.Checked&&form.Pages.TabPages.Count==4,"Classroom settings tab is wired");
   form.Classroom.Checked=false;Check(!form.ReadSettings(p,DateTime.UtcNow).ClassroomMode,"User can disable classroom mode");
   form.Classroom.Checked=true;Check(form.Startup.Checked,"Classroom mode enables login startup");
   form.Pages.SelectedIndex=3;Render(form,Path.Combine(args[1],"classroom-settings.png"));
  }
  bool skipped=false;using(var form=new AutoCorrectionBubble(()=>skipped=true)) {form.SetRemaining(15);Render(form,Path.Combine(args[1],"classroom-countdown.png"));foreach(Control c in form.Controls) if(c is Button) ((Button)c).PerformClick();Check(skipped,"Countdown skip button invokes cancellation");}
  Console.WriteLine("TOTAL: "+count+" classroom checks passed. No display changes.");return 0;
 }
 static void Render(Form f,string path) { f.StartPosition=FormStartPosition.Manual;f.Location=new Point(-30000,-30000);f.Show();using(var b=new Bitmap(f.Width,f.Height)){f.DrawToBitmap(b,new Rectangle(Point.Empty,b.Size));b.Save(path);}f.AutoScaleMode=AutoScaleMode.None;f.Scale(new SizeF(1.5f,1.5f));using(var b=new Bitmap(f.Width,f.Height)){f.DrawToBitmap(b,new Rectangle(Point.Empty,b.Size));b.Save(Path.Combine(Path.GetDirectoryName(path),Path.GetFileNameWithoutExtension(path)+"-150.png"));} }
}
