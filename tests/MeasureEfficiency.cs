using System;
using System.Diagnostics;
using System.Globalization;
using System.Threading;

internal static class MeasureEfficiency {
    static int Main(string[] args) {
        Thread.CurrentThread.CurrentCulture=CultureInfo.InvariantCulture;
        int rounds;
        if(args.Length!=2 || !int.TryParse(args[1],out rounds) || rounds<1 || rounds>6)return 1;
        string suite;
        switch(args[0].ToLowerInvariant()){
            case "pacing":suite="idle:1600 pace:120:240:68 idle:650 pace:60:120:68 idle:750";break;
            case "daily":suite="idle:3600 pulse:48:54:57 int:1:810 zip:4:720 float:2:1200";break;
            case "battery":suite="idle:2900 pulse:48:54:57 int:1:650 float:2:900 zip:4:550";break;
            case "host":suite="idle:3000 pulse:40:54:53 int:1:700 float:2:820 zip:8:450";break;
            case "full":suite="idle:1700 full-int:22:450 full-float:22:620 full-zip:22:570 idle:1400";break;
            case "pool":suite="idle:1700 pool-int:22:450 pool-float:22:620 pool-zip:22:570 idle:1400";break;
            case "parallel":suite="idle:1400 zip:8:800 int:16:430 float:22:600 idle:1100";break;
            case "reading":suite="idle:9200 pulse:50:42:130 idle:1100 idle:1250 idle:1400";break;
            default:return 1;
        }
        var priority=Process.GetCurrentProcess().PriorityClass;
        EnergyWork.Warmup();
        int errors=0;
        bool paced=args[0].ToLowerInvariant()=="pacing";
        if(paced)EnergyWork.PreparePacing();
        bool pool=args[0].ToLowerInvariant()=="pool" || args[0].ToLowerInvariant()=="full";
        using(var clocks=pool?new ClassFrequency():null){
            Console.WriteLine("suite,priority,round,phase,"+EnergyWork.Header+(paced?EnergyWork.PaceHeader:"")+(pool?ClassFrequency.Header:""));
            for(int i=1;i<=rounds;i++){
                foreach(string phase in suite.Split(' ')){
                    if(pool)clocks.Begin();
                    string result=EnergyWork.Run(phase);
                    if(!result.EndsWith(",0"))errors++;
                    Console.WriteLine("{0},{1},{2},{3},{4}",args[0],priority,i,phase,result+(paced?EnergyWork.PaceData:"")+(pool?clocks.End():""));
                }
            }
        }
        return errors==0?0:2;
    }
}
