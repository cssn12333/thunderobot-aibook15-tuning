using System;
using System.Threading;
using System.Windows.Forms;

// This test links the actual PanelWindow message loop against isolated fakes.
// No references to the production hardware, registry or power-plan backends.
static class Install {
    public static readonly Guid Id=Guid.NewGuid();
    public const string Folder="";
    public static bool Host,Saved;
    public static void Log(string line){}
    public static void Undo(){throw new InvalidOperationException();}
    public static void SaveMode(){Saved=Host;}
    public static void Startup(bool yes){}
}
static class Entry {
    public static readonly string Prefix=@"Local\AibookTest."+Guid.NewGuid()+".";
    public static readonly string[] Commands={"daily","host"};
}
static class Plan {
    public static readonly Guid Balanced=Guid.NewGuid();
    public static Guid Active=Install.Id;
    public static bool AC;
    public static void Configure(Guid id,bool host){AC=host;}
    public static bool Limits(Guid id,Policy p){return false;}
    public static void Activate(Guid id){Active=id;}
    public static Guid Current(){return Active;}
    public static string Summary(Guid id,bool dc){return "";}
}
sealed class Thermal {
    public int Starts,Rechecks;
    public Policy Applied;
    public bool Active;
    public bool Assisting{get{return false;}}
    public int F1=2000,F2=2200,A=18,Temp=55;
    public void Retry(){}
    public void Start(Policy p){Starts++;Applied=p;Active=true;}
    public void Stop(){Active=false;}
    public void CheckAfterTransition(){Rechecks++;}
    public void Tick(Policy p,double watts,double busy,double seconds,bool interactive,bool supplemental=false){}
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
        if(!value)throw new Exception("Failed "+name);
        Console.WriteLine("PASS "+name);
    }
    void Broadcast(int code,PowerLineStatus state){
        SystemInformation.PowerStatus.PowerLineStatus=state;
        Message m=Message.Create(Handle,0x218,(IntPtr)code,IntPtr.Zero);
        WndProc(ref m);Application.DoEvents();
    }
    void Command(string command){
        using(var e=EventWaitHandle.OpenExisting(Entry.Prefix+command))e.Set();
        for(int n=0;n<50 && Install.Saved!=(command=="host");n++){
            Thread.Sleep(10);Application.DoEvents();
        }
    }
    bool Is(string mode){
        return thermal.Active && thermal.Applied==policy && energy.Mode==mode &&
            (policy.DC?"battery":policy.Host?"host":"daily")==mode && !Visible && !closed;
    }
    void Exercise(){
        Start("login");
        Check(Is("daily") && IsHandleCreated && poll.Enabled,"hidden daily startup with a message handle");
        Command("host");
        Check(Is("host") && Install.Saved && Plan.AC,"host shortcut changes AC");
        Broadcast(10,PowerLineStatus.Offline);
        Check(Is("battery") && Install.Saved && thermal.Rechecks==1,"automatic unplug preserves AC choice");
        int restarts=thermal.Starts,segments=energy.Segments;
        Command("daily");
        Check(Is("battery") && !Install.Saved && !Plan.AC,"switch future AC profile while unplugged");
        Check(segments==energy.Segments && restarts==thermal.Starts,"no reset of battery statistics or heat controller");
        Broadcast(10,PowerLineStatus.Offline);
        Check(thermal.Starts==restarts,"duplicate power notification ignored");
        Broadcast(10,PowerLineStatus.Online);
        Check(Is("daily") && thermal.Rechecks==2,"automatic replug to newly selected daily");
        Command("host");
        Broadcast(4,PowerLineStatus.Online);
        Check(suspended && !poll.Enabled && !thermal.Active,"standby pauses sensing and gives back hardware");
        Broadcast(10,PowerLineStatus.Offline);
        Check(suspended && !thermal.Active,"unplug during standby is deferred until resume");
        Broadcast(18,PowerLineStatus.Offline);
        Check(Is("battery") && !suspended && poll.Enabled && Install.Saved,"resume follows battery");
        SystemInformation.PowerStatus.PowerLineStatus=PowerLineStatus.Online;
        Tick(false);
        Check(Is("host"),"timer recovers lost AC event");
        Broadcast(10,PowerLineStatus.Unknown);
        Check(Is("battery"),"uncertain power source stays conservative");
        Broadcast(10,PowerLineStatus.Online);
        Check(Is("host"),"known AC restores preferred host");
        Command("daily");
        Check(Is("daily") && !Install.Saved,"return to daily without visible UI");
        Plan.Active=Plan.Balanced;
        Tick(false);
        Check(closed && !thermal.Active,"external scheme releases controller");
    }
    [STAThread] static void Main(){
        Application.EnableVisualStyles();
        using(var form=new PanelWindow())form.Exercise();
    }
}
