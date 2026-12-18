using System;
using System.Threading;
using System.Windows.Forms;

// This test links the actual PanelWindow message loop against isolated fakes.
// No references to the production hardware, registry or power-plan backends.
static class Install {
    public static readonly Guid Id=Guid.NewGuid();
    public const string Folder="";
    public static string Preference="daily",Saved="daily";
    public static bool FailSave;
    public static int Saves;
    public static int Inactive,Sleeps,Wakes,Manual;
    public static void Log(string line){
        if(line.Contains("硬件调度未接管"))Inactive++;
        if(line.Contains("收到睡眠通知"))Sleeps++;
        if(line.Contains("收到唤醒通知"))Wakes++;
        if(line.Contains("手动恢复轮询"))Manual++;
    }
    public static void Undo(){throw new InvalidOperationException();}
    public static void SaveMode(){
        if(FailSave){FailSave=false;throw new InvalidOperationException("simulated preference failure");}
        Saved=Preference;Saves++;
    }
    public static void Startup(bool yes){}
}
static class Entry {
    public static readonly string Prefix=@"Local\AibookTest."+Guid.NewGuid()+".";
    public static readonly string[] Commands={"daily","game","host","preair"};
}
static class Plan {
    public static readonly Guid Balanced=Guid.NewGuid();
    public static Guid Active=Install.Id;
    public static bool AC,FailWrite;
    public static int Writes,Activations;
    public static string Selected;
    public static void Configure(Guid id,bool host){AC=host;Writes++;}
    public static bool Limits(Guid id,Policy p){
        Writes++;
        if(p.DC)return false;
        string next=p.Game?"game":p.Host?"host":"daily";
        bool changed=Selected!=next;
        Selected=next;
        if(FailWrite){FailWrite=false;throw new InvalidOperationException("simulated partial plan write");}
        return changed;
    }
    public static void Activate(Guid id){Active=id;Activations++;}
    public static Guid Current(){return Active;}
    public static string Summary(Guid id,bool dc){return "";}
}
sealed class Thermal {
    public int Starts,Rechecks,AirRequests;
    public bool RequestAir(){AirRequests++;return true;}
    public string Reason="";
    public Policy Applied;
    public bool Active;
    public bool Assisting{get{return false;}}
    public int F1=2000,F2=2200,A=18,Temp=55;
    public bool ResetBeforeClick;
    public bool CheckSelection(){
        if(ResetBeforeClick){Active=false;ResetBeforeClick=false;}
        return Active;
    }
    public void Retry(){}
    public void Start(Policy p){Starts++;Applied=p;Active=true;}
    public void Stop(){Active=false;}
    public void CheckAfterTransition(){Rechecks++;}
    public void Tick(Policy p,double watts,double busy,double seconds,bool interactive,bool supplemental=false){}
    public string LimitNote="",Sensors="CPUS 61";
    public string Detail(){return "";}
}
struct BatteryReading { public bool SupplementingAC {get{return false;}} public static BatteryReading Read(){return new BatteryReading();} }
sealed class Energy {
    public int Segments;
    public string Mode;
    public string FileName="";
    public Energy(string path){}
    public void Begin(string mode,BatteryReading battery){Segments++;Mode=mode;}
    public void End(){}
    public string Describe(bool battery){return "";}
    public void Tick(double a,double b,double c,int d,int e,bool f,bool g,BatteryReading h){}
}
sealed class History : Form {public History(string path){}}
internal sealed partial class PanelWindow {
    static class SystemInformation {
        public static class PowerStatus {
            public static PowerLineStatus PowerLineStatus=System.Windows.Forms.PowerLineStatus.Online;
        }
    }
    static void Check(bool value,string name){
        if(!value){Console.Error.WriteLine("FAIL "+name);throw new Exception("FAILED "+name);}
        Console.WriteLine("PASS "+name);
    }
    void Broadcast(int code,PowerLineStatus state){
        SystemInformation.PowerStatus.PowerLineStatus=state;
        Message m=Message.Create(Handle,0x218,(IntPtr)code,IntPtr.Zero);
        WndProc(ref m);Application.DoEvents();
    }
    void ReadForAWhile(){
        for(int i=0;i<6;i++)policy.UpdateLive(true,52,12,3,10,60);
        ArmInputWatch();
        Check(inputWatch.Enabled && inputWatch.Interval==250 && policy.Economy,"reading uses only the AC input timer");
    }
    void Command(string command){
        using(var e=EventWaitHandle.OpenExisting(Entry.Prefix+command))e.Set();
        for(int n=0;n<50;n++){
            Thread.Sleep(10);Application.DoEvents();
            if(n>=3 && Install.Saved==command)break;
        }
    }
    bool Is(string mode){
        return thermal.Active && thermal.Applied==policy && energy.Mode==mode &&
            (policy.DC?"battery":policy.Game?"game":policy.Host?"host":"daily")==mode && !Visible && !closed;
    }
    void Exercise(){
        Check(AcChoice.Parse(" host\r\n")=="host" && AcChoice.Parse("game")=="game" &&
            AcChoice.Parse(null)=="daily" && AcChoice.Parse("unknown")=="daily","legacy and new preferences");
        var staged=AcChoice.Create("game",true);
        Check(staged.DC && !staged.Host && !staged.Game,"a stored game preference cannot override battery");
        Start("login");
        Check(Is("daily") && IsHandleCreated && poll.Enabled,"hidden daily startup with a message handle");
        Check(quiet.Right<game.Left && game.Right<fast.Left && fast.Right<=ClientSize.Width,
            "three AC buttons fit without overlapping");
        Dispatch("preair");
        Check(thermal.AirRequests==0,"ignore airflow request on daily");
        Command("host");
        Check(Is("host") && Install.Saved=="host" && Plan.AC && Plan.Selected=="host","host shortcut changes AC");
        int initial=thermal.Starts;
        Command("preair");
        Check(thermal.AirRequests==1 && Is("host") && thermal.Starts==initial,"explicit airflow keeps AC selection");
        var original=policy;
        Command("game");
        Check(Is("game") && policy==original && thermal.Starts==initial && policy.Host && policy.Game &&
              Install.Saved=="game" && Plan.Selected=="game","host to game keeps thermal history and changes policy");
        DrawPanel();
        Check(mode.Text=="游戏性能" && game.BackColor==Purple && fast.BackColor==Pale,"gaming highlight");
        thermal.LimitNote="CPUS 温度保护";DrawPanel();
        Check(caption.Text==thermal.LimitNote && sensors.Text==thermal.Sensors && sensors.Bottom<=mean.Top,
            "a protection reason and auxiliary temperatures are visible without covering the energy line");
        thermal.LimitNote="";DrawPanel();
        Check(!caption.Text.Contains("保护"),"protective status clears on recovery");
        int writes=Plan.Writes,activations=Plan.Activations,saves=Install.Saves,records=energy.Segments;
        Command("game");
        Check(Plan.Writes==writes && Plan.Activations==activations && Install.Saves==saves &&
              energy.Segments==records && thermal.Starts==initial,"repeat shortcut has no plan, file or hardware writes");
        Dispatch("preair");
        Check(thermal.AirRequests==2 && Plan.Writes==writes && Plan.Activations==activations && Install.Saves==saves &&
              energy.Segments==records && thermal.Starts==initial,"game airflow does not touch the plan or session");
        Plan.FailWrite=true;
        bool failed=false;
        try{Choose("host");}catch(InvalidOperationException){failed=true;}
        Check(failed && Is("game") && Install.Preference=="game" && Install.Saved=="game" &&
            Plan.Selected=="game" && energy.Segments==records && thermal.Starts==initial,
            "recover previous gaming policy after a partial plan write");
        failed=false;Install.FailSave=true;
        try{Choose("host");}catch(InvalidOperationException){failed=true;}
        Check(failed && Is("game") && Install.Preference=="game" && Install.Saved=="game" &&
            Plan.Selected=="game" && energy.Segments==records && thermal.Starts==initial,
            "failed persistence cannot leave an unintended performance profile");
        Command("host");
        Check(Is("host") && original==policy && thermal.Starts==initial && Plan.Selected=="host" &&
            energy.Segments==records+1,"game to host retains thermal state and starts a new measurement");
        thermal.ResetBeforeClick=true;int beforeRepair=thermal.Starts;
        Command("host");
        Check(Is("host") && !thermal.ResetBeforeClick && thermal.Starts==beforeRepair+1,
            "same shortcut rechecks ownership before the next timer tick");
        Broadcast(10,PowerLineStatus.Offline);
        Check(Is("battery") && Install.Saved=="host" && thermal.Rechecks==1,"automatic unplug preserves AC choice");
        int restarts=thermal.Starts,segments=energy.Segments;
        Dispatch("preair");
        Check(thermal.AirRequests==2 && Is("battery"),"ignore airflow on battery");
        Command("game");
        DrawPanel();
        Check(Is("battery") && Install.Saved=="game" && Plan.Selected=="game" && game.BackColor==Purple &&
              mode.Text=="离电续航" && sub.Text.Contains("游戏性能"),"select game on DC without applying it");
        Check(segments==energy.Segments && restarts==thermal.Starts,"staging game preserves battery history");
        failed=false;Install.FailSave=true;
        try{Choose("daily");}catch(InvalidOperationException){failed=true;}
        Check(failed && Is("battery") && Install.Preference=="game" && Install.Saved=="game" &&
              Plan.Selected=="game" && segments==energy.Segments && restarts==thermal.Starts,
              "failed staged preference retains battery history and previous AC settings");
        Broadcast(10,PowerLineStatus.Online);
        Check(Is("game") && thermal.Rechecks==2,"replug automatically applies staged game");
        Broadcast(10,PowerLineStatus.Offline);
        restarts=thermal.Starts;segments=energy.Segments;
        Command("daily");
        Check(Is("battery") && Install.Saved=="daily" && !Plan.AC,"switch future AC profile while unplugged");
        Check(segments==energy.Segments && restarts==thermal.Starts,"no reset of battery statistics or heat controller");
        Broadcast(10,PowerLineStatus.Offline);
        Check(thermal.Starts==restarts,"duplicate power notification ignored");
        Broadcast(10,PowerLineStatus.Online);
        Check(Is("daily") && thermal.Rechecks==4,"automatic replug to newly selected daily");
        ReadForAWhile();
        int passiveWrites=Plan.Writes,passiveStarts=thermal.Starts,passiveEnergy=energy.Segments;
        CheckInput(43);
        Check(Plan.Writes==passiveWrites && policy.Economy && inputWatch.Enabled,"no writes while still reading");
        Plan.Selected="idle";
        int preActivate=Plan.Activations;
        CheckInput(.16);
        Check(!inputWatch.Enabled && !policy.Economy && Plan.Writes==passiveWrites+1 &&
              Plan.Activations==preActivate+1 && thermal.Starts==passiveStarts && energy.Segments==passiveEnergy,
              "first input restores normal AC parameters without a controller restart");
        CheckInput(.2);
        Check(Plan.Writes==passiveWrites+1,"duplicate activity is ignored");
        policy.UpdateLive(true,52,13,4,10,50);
        Check(!policy.Economy,"same cooldown after early input recovery");
        ReadForAWhile();
        Command("host");
        Broadcast(4,PowerLineStatus.Online);
        Check(suspended && !poll.Enabled && !thermal.Active,"standby pauses sensing and gives back hardware");
        Check(!inputWatch.Enabled,"no reading timer after daily to host and standby");
        Broadcast(10,PowerLineStatus.Offline);
        Check(suspended && !thermal.Active,"unplug during standby is deferred until resume");
        Broadcast(18,PowerLineStatus.Offline);
        Check(Is("battery") && !suspended && poll.Enabled && Install.Saved=="host","resume follows battery");
        SystemInformation.PowerStatus.PowerLineStatus=PowerLineStatus.Online;
        Tick(false);
        Check(Is("host"),"timer recovers lost AC event");
        Broadcast(10,PowerLineStatus.Unknown);
        Check(Is("battery"),"uncertain power source stays conservative");
        Broadcast(10,PowerLineStatus.Online);
        Check(Is("host"),"known AC restores preferred host");
        Command("daily");
        Check(Is("daily") && Install.Saved=="daily","return to daily without visible UI");
        ReadForAWhile();
        double missing=-1;CheckInput(missing);
        Check(!inputWatch.Enabled && !policy.Economy,"unavailable last-input information fails toward responsiveness");
        ReadForAWhile();
        Plan.FailWrite=true;CheckInput(.1);
        Check(failures==1 && !inputWatch.Enabled,"partial fast restore uses bounded recovery");
        Tick(false);
        Check(failures==0 && Is("daily") && !inputWatch.Enabled,"ordinary timer repairs a failed fast restore");
        ReadForAWhile();
        Command("game");
        Broadcast(4,PowerLineStatus.Online);
        Broadcast(18,PowerLineStatus.Online);
        Check(Is("game") && !suspended && poll.Enabled && Plan.Selected=="game","gaming selection survives resume");
        Check(!inputWatch.Enabled,"game resume never enables daily watcher");
        int checks=thermal.Rechecks;
        Broadcast(4,PowerLineStatus.Online);
        Broadcast(4,PowerLineStatus.Online);
        Check(Install.Sleeps==3 && Install.Wakes==2,"sleep and wake diagnostics ignore a duplicate sleep message");
        Command("game");
        Check(Is("game") && !suspended && poll.Enabled && thermal.Rechecks==checks+1 && Install.Manual==1,
              "same AC shortcut recovers polling without a resume message");
        Broadcast(10,PowerLineStatus.Offline);
        Broadcast(4,PowerLineStatus.Offline);
        Command("host");
        Check(Is("battery") && Install.Saved=="host" && !suspended && poll.Enabled && thermal.Rechecks==checks+3 &&
            Install.Manual==2,"manual recovery rechecks DC even when selecting the next AC preference");
        Broadcast(10,PowerLineStatus.Online);
        Check(Is("host"),"replug after manual wake follows the staged profile");
        thermal.Active=false;thermal.Reason="模拟外部接管";
        ReportHardware();ReportHardware();
        Check(Install.Inactive==1,"inactive hardware reason is logged once");
        thermal.Reason="等待驱动恢复";ReportHardware();
        Check(Install.Inactive==2,"a new inactive reason is visible");
        Command("host");
        Check(Is("host") && lastInactive==null,"a retry clears the inactive diagnostic latch");
        Command("daily");
        ReadForAWhile();
        SystemInformation.PowerStatus.PowerLineStatus=PowerLineStatus.Offline;
        CheckInput(.2);
        Check(Is("battery") && !inputWatch.Enabled && Install.Saved=="daily",
              "unplug before input cannot reapply the AC interaction settings");
        int dcWrites=Plan.Writes;
        CheckInput(0);ArmInputWatch();
        Check(!inputWatch.Enabled && dcWrites==Plan.Writes,"DC input has no watcher or AC write");
        Broadcast(10,PowerLineStatus.Online);
        ReadForAWhile();
        Broadcast(4,PowerLineStatus.Online);
        Check(!inputWatch.Enabled && suspended,"standby stops an armed reading timer");
        Broadcast(18,PowerLineStatus.Online);
        Check(Is("daily") && !inputWatch.Enabled && !policy.Economy,"wake starts with interactive settings");
        ReadForAWhile();
        Plan.Active=Plan.Balanced;
        Tick(false);
        Check(closed && !thermal.Active,"external scheme releases controller");
        int released=Plan.Writes;
        CheckInput(.1);
        Check(closed && Plan.Writes==released && Plan.Active==Plan.Balanced,
              "late activity cannot reclaim a released external plan");
    }
    [STAThread] static void Main(){
        Application.EnableVisualStyles();
        using(var form=new PanelWindow())form.Exercise();
    }
}
