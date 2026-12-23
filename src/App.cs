using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.IO;
using System.Windows.Forms;
using Microsoft.Win32;
using System.Threading;
using System.Collections.Generic;

// "host" stays the on-disk and IPC spelling for the old performance shortcut.
internal static class AcChoice {
    public static bool Valid(string s){return s=="daily" || s=="host" || s=="game";}
    public static string Parse(string s){
        string key=(s??"").Trim();
        return Valid(key)?key:"daily";
    }
    public static string Label(string s){return s=="game"?"游戏性能":s=="host"?"多核性能":"日用静音";}
    public static Policy Create(string s,bool dc){return new Policy(s=="host" || s=="game",dc,s=="game");}
}

internal static class Install {
    public static readonly string Folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"AibookTuner3");
    static string PathOf(string name){return Path.Combine(Folder,name);}
    const string RunKey=@"Software\Microsoft\Windows\CurrentVersion\Run";
    const string Item="AibookTuner3";
    public static Guid Id,Old;
    public static string Preference="daily";
    public static void Log(string s){
        try {
            string f=PathOf("events.log");
            if(File.Exists(f)&&new FileInfo(f).Length>262144){File.Copy(f,f+".old",true);File.Delete(f);}
            File.AppendAllText(f,DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")+"  "+s+Environment.NewLine);
        }catch(IOException){}catch(UnauthorizedAccessException){}
    }
    static void Save(string name,string text){
        string p=PathOf(name);File.WriteAllText(p+".tmp",text);
        if(File.Exists(p))File.Replace(p+".tmp",p,null);else File.Move(p+".tmp",p);
    }
    public static void SaveMode(){Save("preference.txt",Preference);}
    public static bool Load(){
        Directory.CreateDirectory(Folder);
        Preference=AcChoice.Parse(File.Exists(PathOf("preference.txt"))?File.ReadAllText(PathOf("preference.txt")):null);
        if(!File.Exists(PathOf("plans.txt")))return false;
        string[] a=File.ReadAllLines(PathOf("plans.txt"));Id=Guid.Parse(a[0]);Old=Guid.Parse(a[1]);
        if(Id==Guid.Empty||Old==Id||Id==Plan.Balanced)throw new Exception("方案记录无效，已停止写入");
        return true;
    }
    public static void Create(){
        Old=Plan.Current(); Id=Plan.Clone();
        try{Save("plans.txt",Id+"\r\n"+Old);}
        catch{Plan.Delete(Id);throw;}
    }
    public static void Startup(bool yes){
        using(var reg=Registry.CurrentUser.CreateSubKey(RunKey)){
            if(yes)reg.SetValue(Item,"\""+Application.ExecutablePath+"\" login");
            else reg.DeleteValue(Item,false);
        }
    }
    public static void RemoveDriverTask(){
        const string task="AibookTuner4-BOE-Start";
        string tool=Path.Combine(Environment.SystemDirectory,"schtasks.exe");
        try{
            var query=new ProcessStartInfo(tool,"/Query /TN "+task){CreateNoWindow=true,UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true};
            using(var p=Process.Start(query)){p.StandardOutput.ReadToEnd();p.StandardError.ReadToEnd();p.WaitForExit();if(p.ExitCode!=0)return;}
            var remove=new ProcessStartInfo(tool,"/Delete /TN "+task+" /F"){UseShellExecute=true,Verb="runas",WindowStyle=ProcessWindowStyle.Hidden};
            using(var p=Process.Start(remove)){
                p.WaitForExit();if(p.ExitCode!=0)throw new Exception("任务删除失败");
            }
            Log("已取消原厂驱动登录任务");
        }catch(Exception ex){
            Log("保留原厂驱动登录任务 "+ex.Message);
            MessageBox.Show("驱动登录任务仍在，请在任务计划程序删除 "+task+"。","雷神调度");
        }
    }
    public static void Undo(bool removeTask=true){
        if(Load()){
            if(Plan.Current()==Id){
                try{Plan.Activate(Old);}catch{Plan.Activate(Plan.Balanced);}
            }
            if(Plan.Owned(Id))Plan.Delete(Id);
            File.Delete(PathOf("plans.txt"));
        }
        Startup(false); File.Delete(PathOf("preference.txt"));if(removeTask)RemoveDriverTask();Log("还原完成，已取消登录启动。");
    }
}
internal static class Entry {
    public const string Prefix=@"Local\AibookTune3.";
    public static readonly string[] Commands={"host","game","daily","status","restore","start","preair"};
    [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr v);
    [STAThread] static int Main(string[] args){
        SetProcessDpiAwarenessContext((IntPtr)(-4));
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        string cmd=args.Length>0?args[0]:"status";
        if(cmd!="login" && Array.IndexOf(Commands,cmd)<0)return 2;
        try{
            bool created;
            using(var mutex=new Mutex(true,Prefix+"main",out created)){
                if(!created){
                    if(cmd=="login")return 0;
                    for(int k=0;k<30;k++){
                        try{using(var e=EventWaitHandle.OpenExisting(Prefix+cmd)){e.Set();return 0;}}
                        catch(WaitHandleCannotBeOpenedException){Thread.Sleep(100);}
                    }
                    throw new Exception("已有调度进程尚未就绪，请查看 events.log");
                }
                // An airflow request can only reach an existing controller. Never
                // create a plan or start managing hardware for this command.
                if(cmd=="preair")return 3;
                if(cmd=="restore"){Thermal.Recover();Install.Undo();return 0;}
                bool exists=Install.Load();
                if(cmd=="status"&&(!exists||Plan.Current()!=Install.Id)){
                    MessageBox.Show("调度未运行。双击「一键启动调度」即可启用。","雷神 aibook 15");return 0;
                }
                if(cmd=="login"&&(!exists||Plan.Current()!=Install.Id))return 0;
                string model=Convert.ToString(Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\BIOS","SystemProductName",""));
                string processor=Convert.ToString(Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0","ProcessorNameString",""));
                if(model.Trim().ToLowerInvariant()!="aibook 15"||!processor.Contains("155H")) throw new Exception("此预设仅供 aibook 15 / 155H 使用。");
                if(exists && !Plan.Owned(Install.Id))throw new Exception("未找到上次的专属方案。请先运行一键恢复原厂，再启动。");
                if(!exists)Install.Create();
                try{
                    using(var ui=new PanelWindow()){
                        ui.Start(cmd);Application.Run();
                    }
                }catch{
                    if(!exists)Install.Undo(false);
                    throw;
                }
            }
            return 0;
        }catch(Exception ex){
            Install.Log(ex.ToString());
            if(cmd!="login")MessageBox.Show(ex.Message,"雷神调度未完成",MessageBoxButtons.OK,MessageBoxIcon.Warning);
            return 1;
        }
    }
}
internal sealed partial class PanelWindow:Form {
    System.Windows.Forms.Timer poll=new System.Windows.Forms.Timer();
    // AC reading only. This timer does not sample EC, RAPL, or individual keys.
    readonly System.Windows.Forms.Timer inputWatch=new System.Windows.Forms.Timer{Interval=250};
    List<EventWaitHandle> events=new List<EventWaitHandle>();
    List<RegisteredWaitHandle> waits=new List<RegisteredWaitHandle>();
    Policy policy; readonly Thermal thermal=new Thermal();
    Sample sensor=new Sample();
    readonly Energy energy=new Energy(Install.Folder);
    bool suspended;
    [StructLayout(LayoutKind.Sequential)] struct LastInput { public uint size,time; }
    [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LastInput input);
    // Ask Windows for time since activity only. No global keyboard or mouse hooks.
    static double InactiveSeconds(){
        var v=new LastInput{size=8};
        return GetLastInputInfo(ref v)?unchecked((uint)Environment.TickCount-v.time)*.001:-1;
    }
    BatteryReading BatterySample(){
        return policy.DC?BatteryReading.Read():new BatteryReading();
    }
    int failures;
    bool closed;
    string lastInactive;
    bool Battery {get{return SystemInformation.PowerStatus.PowerLineStatus!=PowerLineStatus.Online;}}
    string Profile {get{return policy.DC?"battery":policy.Game?"game":policy.Host?"host":"daily";}}
    string Mode {get{return policy.DC?"离电续航":AcChoice.Label(Profile);}}
    void ReportHardware(){
        if(thermal.Active){lastInactive=null;return;}
        string reason=string.IsNullOrEmpty(thermal.Reason)?"控制器已停止":thermal.Reason;
        if(lastInactive==reason)return;
        Install.Log(Mode+"  硬件调度未接管  "+reason);
        lastInactive=reason;
    }
    void Dispatch(string cmd) {
        if(closed)return;
        try{
            if(cmd=="restore"){poll.Stop();thermal.Stop(); Install.Undo();Exit();return;}
            if(cmd=="status"){Reveal();return;}
            if(cmd=="preair"){
                if(!suspended && policy!=null && policy.Host && !policy.DC && !Battery &&
                    thermal.Active && Plan.Current()==Install.Id)thermal.RequestAir();
                return;
            }
            bool choose=AcChoice.Valid(cmd);
            if(!choose && cmd!="start")return;
            // A user command can arrive after sleep even if Windows never sent
            // the matching resume message. Never leave the poll loop stopped.
            bool wake=suspended;
            if(wake){
                suspended=false;poll.Start();
                Install.Log("手动恢复轮询，重新核验供电和硬件  "+cmd);
                if(Plan.Current()!=Install.Id){Exit();return;}
            }
            try{
                if(choose)Choose(cmd,wake);
                else {thermal.Retry();Apply(true);Install.Startup(true);}
            }finally{if(wake && !closed)thermal.CheckAfterTransition();}
        }catch(Exception e){Install.Log(e.ToString());MessageBox.Show(e.Message,"调度切换失败");}
    }
    void PrepareAC(bool configure){
        var ac=AcChoice.Create(Install.Preference,false);
        if(configure)Plan.Configure(Install.Id,ac.Host);
        Plan.Limits(Install.Id,ac);
    }
    void SelectPerformance(bool game){
        // Keep the controller, fan hold, power cooldown and sampling interval.
        policy.SwitchGame(game);
        bool dirty=Plan.Limits(Install.Id,policy);
        if(Plan.Current()!=Install.Id)throw new InvalidOperationException("电源方案已由外部切换");
        if(dirty)Plan.Activate(Install.Id);
    }
    void Choose(string next,bool wake=false){
        if(Plan.Current()!=Install.Id){Exit();return;}
        string previous=Install.Preference;
        bool dc=Battery;
        bool stage=!wake && policy.DC && dc;
        bool current=!wake && !dc && !policy.DC && thermal.CheckSelection();
        if(!wake && next==previous && (stage || (current && Profile==next)))return;
        bool shared=current && policy.Host && next!="daily";
        try{
            Install.Preference=next;
            if(stage){
                // Do not reset DC temperature history or split a battery record.
                PrepareAC(true);
                Install.Log("下次插电使用"+AcChoice.Label(next));
            }else if(shared){
                SelectPerformance(next=="game");
                Install.Log(Mode+"  "+Plan.Summary(Install.Id,false));
            }else{
                if(wake || !thermal.Active)thermal.Retry();
                Apply(true);
            }
            if(previous!=next)Install.SaveMode();
        }catch{
            Install.Preference=previous;
            try{
                if(Plan.Current()!=Install.Id)Exit();
                else if(stage && Battery)PrepareAC(true);
                else if(shared && !Battery)SelectPerformance(previous=="game");
                else Apply(true);
            }catch(Exception restore){
                // Let the normal bounded retry path reapply the saved profile.
                Install.Log("恢复上次档位失败 "+restore.Message);
                failures=1;poll.Interval=1000;
            }
            if(!closed)RefreshView();
            throw;
        }
        if(shared){
            energy.Begin(Profile,BatterySample());
            sensor.Tick();
        }
        RefreshView();
    }
    void ArmInputWatch(){
        if(!closed)inputWatch.Enabled=!suspended && failures==0 && policy!=null &&
            !policy.DC && !policy.Host && policy.Economy && thermal.Active;
    }
    void CheckInput(double idle){
        if(closed || !inputWatch.Enabled || idle>=5)return;
        inputWatch.Stop();
        if(suspended || failures>0 || policy==null || policy.DC || policy.Host || !policy.Economy)return;
        try{
            if(Plan.Current()!=Install.Id){Exit();return;}
            if(Battery){Tick(false);return;}
            if(!thermal.Active || !policy.EndEconomy())return;
            bool dirty=Plan.Limits(Install.Id,policy);
            if(Plan.Current()!=Install.Id){Exit();return;}
            if(dirty)Plan.Activate(Install.Id);
            Install.Log(Mode+"  恢复交互响应  "+policy.Limit);
            if(Visible)RefreshView();
        }catch(Exception e){
            // Ask the normal bounded recovery loop to recheck ownership and supply.
            Install.Log("恢复交互设置失败 "+e.Message);
            failures=1;poll.Interval=1000;
        }
    }
    void Apply(bool all){
        inputWatch.Stop();
        var p=AcChoice.Create(Install.Preference,Battery);
        PrepareAC(all);
        Plan.Limits(Install.Id,new Policy(false,true));
        Plan.Activate(Install.Id);
        policy=p; thermal.Start(p);ReportHardware();
        energy.Begin(Profile,BatterySample());
        sensor.Tick();
        poll.Interval=policy.DC?4000:1000;
        Install.Log(Mode+"  "+Plan.Summary(Install.Id,policy.DC));
        RefreshView();
    }
    public void Start(string cmd){
        IntPtr handle=Handle;
        AppDomain.CurrentDomain.ProcessExit+=delegate{thermal.Stop();};
        AppDomain.CurrentDomain.UnhandledException+=delegate{Install.Log("未处理异常，归还硬件控制");thermal.Stop();};
        Application.ApplicationExit+=delegate{thermal.Stop();};
        foreach(string name in Entry.Commands){
            var ev=new EventWaitHandle(false,EventResetMode.AutoReset,Entry.Prefix+name);
            events.Add(ev);
            string local=name;
            waits.Add(ThreadPool.RegisterWaitForSingleObject(ev,delegate(object state,bool timeout){
                if(!closed && IsHandleCreated)try{BeginInvoke((Action)delegate{Dispatch(local);});}catch(InvalidOperationException){}
            },null,Timeout.Infinite,false));
        }
        string previous=Install.Preference;
        if(AcChoice.Valid(cmd))Install.Preference=cmd;
        try{
            Apply(true);
            if(cmd!="login")Install.Startup(true);
            if(AcChoice.Valid(cmd) || cmd=="start")Install.SaveMode();
        }catch{
            thermal.Stop();
            if(previous!=Install.Preference){
                Install.Preference=previous;
                try{
                    PrepareAC(true);
                    if(Plan.Current()==Install.Id)Plan.Activate(Install.Id);
                }catch(Exception restore){Install.Log("恢复上次插电设置失败 "+restore.Message);}
            }
            throw;
        }
        inputWatch.Tick+=delegate{CheckInput(InactiveSeconds());};
        poll.Tick+=delegate{Tick(false);};poll.Start();
        if(cmd=="status")Reveal();
    }
    protected override void WndProc(ref Message m){
        base.WndProc(ref m);
        if(m.Msg==0x16 && m.WParam!=IntPtr.Zero && !closed){Exit();return;}
        if(m.Msg==0x218 && policy!=null && !closed){ // PBT_APMPOWERSTATUSCHANGE / automatic resume
            int code=m.WParam.ToInt32();
            if(code==4){
                if(suspended)return;
                Install.Log("收到睡眠通知，暂停轮询并归还硬件  "+Mode);
                suspended=true;inputWatch.Stop();poll.Stop();thermal.Stop();energy.End();return;
            }
            bool resume=code==18 || (code==7 && suspended);
            if(resume){
                Install.Log("收到唤醒通知，恢复轮询并核验硬件  "+code);
                suspended=false;poll.Start();
            }
            if(!suspended && ((code==10 && Battery!=policy.DC) || resume))
                BeginInvoke((Action)delegate{Tick(resume);});
        }
    }
    void Tick(bool resumed){
        if(closed||suspended)return;
        try{
            if(Plan.Current()!=Install.Id){Install.Log("检测到外部切换，停止调度。");Exit();return;}
            if(resumed||policy.DC!=Battery||failures>0){
                bool change=resumed||policy.DC!=Battery;
                thermal.Retry();Apply(failures>0);
                if(change)thermal.CheckAfterTransition();
                failures=0;return;
            }
            bool valid=sensor.Tick();
            double idle=policy.DC||policy.Host?-1:InactiveSeconds();
            if(valid){
                thermal.Tick(policy,sensor.Watts,sensor.Busy,sensor.Seconds,idle>=0 && idle<10,
                    !policy.DC && (policy.Host || policy.Wide || sensor.Busy>=62) && BatteryReading.Read().SupplementingAC);
                ReportHardware();
                energy.Tick(sensor.Seconds,sensor.Watts,sensor.Busy,thermal.Active?thermal.F1:-1,
                    thermal.Active?thermal.F2:-1,policy.Economy,policy.Wide,BatterySample());
            }else if(sensor.Seconds>=30){
                energy.End();thermal.Retry();Apply(false);thermal.CheckAfterTransition();return;
            }
            if(valid && policy.UpdateLive(thermal.Active,thermal.Temp,sensor.Watts,sensor.Busy,sensor.Seconds,idle)){
                bool dirty=Plan.Limits(Install.Id,policy);
                if(Plan.Current()!=Install.Id){Exit();return;}
                if(dirty)Plan.Activate(Install.Id);
                Install.Log(String.Format("{0}  {1}  {2:F1} W  CPU {3:F0}%  {4}",Mode,policy.Label,sensor.Watts,sensor.Busy,policy.Limit));
            }
            poll.Interval=policy.DC?(Visible||policy.Index>0||policy.Wide||sensor.Busy>=38||thermal.Temp>78?3000:8000):(policy.Host||thermal.Temp>84||thermal.A>33||(thermal.Active&&policy.Wide)?1000:2000);
            RefreshView();failures=0;ArmInputWatch();
        }catch(Exception e){
            inputWatch.Stop();Install.Log(e.Message);poll.Interval=5000;
            if(++failures>=3){
                try{if(Plan.Current()==Install.Id)Plan.Activate(Plan.Balanced);}catch(Exception ex){Install.Log(ex.Message);}
                Exit();
            }
        }
    }
    void Exit(){
        if(closed)return;closed=true;inputWatch.Stop();poll.Stop();thermal.Stop();energy.End();
        foreach(var w in waits)w.Unregister(null);
        foreach(var e in events)e.Dispose();
        sensor.Dispose();inputWatch.Dispose();poll.Dispose();Application.ExitThread();
    }
}
