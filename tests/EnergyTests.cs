using System.Linq;
using System;
using System.IO;
class EnergyTests {
    static int count;
    static void Check(bool ok,string text){
        if(!ok){Console.Error.WriteLine("FAIL "+text);throw new Exception("FAILED "+text);}
        Console.WriteLine("PASS "+text);count++;
    }
    static BatteryReading DC(uint mWh,int rate){
        return new BatteryReading{Present=1,Discharging=1,RemainingMWh=mWh,MaxMWh=60030,Rate=rate};
    }
    static void Main(){
        var dir=Path.Combine(Path.GetTempPath(),"AibookEnergy-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var s=new Energy(dir);
        try{
            var invalid=new BatteryReading();
            var battery=DC(50000,-12500);
            Check(battery.Valid&&battery.Watts==12.5,"signed mW to W");
            Check(!invalid.Valid&&invalid.Watts<0&&DC(65000,-9000).Watts<0,"absent or invalid pack");
            Check(DC(50000,-1).Watts<0&&DC(50000,int.MinValue).Watts<0&&DC(50000,17000).Watts<0,"unknown and charging values");
            battery.AC=1;
            Check(battery.SupplementingAC,"recognize a 12.5 W drain with AC online");
            battery.Charging=1;
            Check(!battery.SupplementingAC,"ignore inconsistent charging and discharging indicators");
            battery.Charging=0;battery.Rate=-2700;
            Check(!battery.SupplementingAC,"ignore small transient adapter readings");
            battery.Rate=-12500;
            Check(!battery.Valid,"AC never exports DC watts");
            s.Begin("daily",battery);
            s.Tick(2,20,10,1700,2000,false,false,battery);
            s.Tick(6,10,12,1900,2150,false,false,battery);
            Check(s.Package==12.5&&s.Discharge<0,"irregular windows weighted by elapsed seconds");
            s.End();
            Check(!File.Exists(s.FileName),"do not write tiny samples");
            s.Begin("battery",DC(50000,-14400));
            for(int i=1;i<=60;i++)s.Tick(5,7,20,0,0,true,false,DC((uint)(50000-i*20),-14400));
            var lines=File.ReadAllLines(s.FileName);
            Check(lines.Length==2 && lines[1].Contains(",battery,300.00,7.00,20.00,14.40,1200,0.00,0.00,300.00,0.00"),"five minute DC sample with zero RPM");
            Check(s.RecentDC==14.4&&s.RecentPkg==7 && s.Seconds==0,"recent block retained");
            s.Begin("daily",invalid);
            Check(s.RecentDC<0&&s.CurrentDC<0&&s.RecentPkg<0,"no cross-mode pollution");
            for(int i=0;i<7;i++)s.Tick(8,-1,22,-1,-1,false,true,invalid);
            s.End();
            Check(File.ReadAllLines(s.FileName)[2].Contains(",daily,56.00,,22.00,,,,,0.00,56.00"),"missing meters and fans blank");
            s.Begin("battery",DC(50000,-5000));
            for(int i=0;i<10;i++)s.Tick(5,5,17,0,0,false,false,DC(50000,-5000));
            s.Tick(3600,99,100,3300,3500,false,false,DC(49000,-10000));
            Check(s.Seconds==0&&File.ReadAllLines(s.FileName)[3].Contains(",50.00,5.00,17.00,5.00,0,"),"exclude sleep from energy");
            for(int i=0;i<8;i++)s.Tick(5,6,20,0,0,false,false,DC(58000,-12000));
            s.End();
            Check(File.ReadAllLines(s.FileName)[4].Contains(",12.00,,0.00"),"gauge increase is not a drain");
            s.Begin("battery",DC(60000,-11000));
            for(int i=0;i<8;i++)s.Tick(5,5,16,0,0,false,false,DC(25000,-11000));
            s.End();
            Check(File.ReadAllLines(s.FileName)[5].Contains(",11.00,,0.00"),"implausible drain suppressed");
            File.WriteAllText(s.FileName,new string('x',262145));
            s.Begin("battery",DC(50000,-5100));
            for(int i=0;i<6;i++)s.Tick(6,3,10,100,200,false,false,invalid);
            s.End();
            Check(File.Exists(Path.ChangeExtension(s.FileName,"prev.csv"))&&File.ReadAllLines(s.FileName).Length==2,"bound history storage");
            Check(s.RecentDC<0 && s.CurrentDC<0,"missing DC telemetry stays unknown");
            string[] data={Energy.Header,
                "2026-12-15 08:03:00,daily,60,27,20,,,2100,2400,0,0",
                "2026-12-15 08:04:00,battery,60,9,11,18,300,0,0,0,0",
                "2026-12-15 08:07:00,battery,180,5,8,10,500,0,0,0,0"};
            var block=new RecentUse(data);
            Check(block.Rows==2 && block.Package==6 && block.Battery==12 && block.Drain==800,"weighted power and capacity for one profile");
            data[2]=data[2].Replace("08:04","07:04");
            block=new RecentUse(data);
            Check(block.Rows==1 && block.Duration==180 && block.Drain==500,"time gap ends the previous session");
            data[3]=data[3].Replace("10,500",",");
            block=new RecentUse(data);
            Check(block.Battery<0&&block.Drain<0&&block.Package==5,"no guessed battery values");
            Check(new RecentUse(new string[0]).Rows==0&&new RecentUse(new[]{Energy.Header,"bad"}).Rows==0,"missing and partial history");
            string[] many=new string[9];many[0]=Energy.Header;
            for(int j=1;j<9;j++)many[j]=data[1].Replace("08:03","08:0"+j);
            block=new RecentUse(many);
            Check(block.Rows==6 && block.Duration==360 && block.Battery<0,"cap recent summary to six entries");
            string[] profiles={Energy.Header,
                "2026-12-15 08:01:00,host,60,42,58,,,4200,4350,0,0",
                "2026-12-15 08:02:00,game,60,30,30,,,3450,3550,0,0",
                "2026-12-15 08:03:00,game,60,32,32,,,3500,3600,0,0"};
            block=new RecentUse(profiles);
            Check(block.Rows==2 && block.Package==31 && block.Mode=="game" && block.ToString().Contains("游戏"),
                  "gaming history starts its own segment even with continuous AC power");
            block=new RecentUse(new[]{Energy.Header,profiles[1]});
            Check(block.Rows==1 && block.Mode=="host" && block.ToString().Contains("主机"),
                  "legacy host history remains readable");
            block=new RecentUse(new[]{Energy.Header,profiles[1],"2026-12-15 08:02:00,compute,60,50,79,,,4200,4350,0,60"});
            Check(block.Rows==1 && block.Package==50 && block.ToString().Contains("多核"),
                  "v6 compute history is not averaged with old host records");
            Check(RecentUse.ModeName("unknown")==null && RecentUse.ModeName("daily")=="日用" &&
                  RecentUse.ModeName("battery")=="续航","unknown profiles are not classified as daily");
            s.Begin("game",invalid);
            for(int i=0;i<6;i++)s.Tick(6,35,32,4100,4200,false,false,invalid);
            s.Begin("host",invalid);
            var gameRows=File.ReadAllLines(s.FileName);
            Check(s.RecentPkg<0 && s.Seconds==0 && gameRows[gameRows.Length-1].Contains(",game,36.00,35.00,"),
                "switching from game to host saves only the completed segment");
            for(int i=0;i<6;i++)s.Tick(6,54,84,4600,4700,false,true,invalid);
            s.End();
            Check(File.ReadAllLines(s.FileName).Last().Contains(",compute,36.00,54.00,"),
                "new host samples use the compute history key");
        }finally{
            File.Delete(s.FileName);
            File.Delete(Path.ChangeExtension(s.FileName,"prev.csv"));
            Directory.Delete(dir);
        }
    }
}
