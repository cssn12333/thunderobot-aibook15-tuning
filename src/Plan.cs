using System;
using System.Runtime.InteropServices;
using System.ComponentModel;
using System.IO;
using System.Text;
using System.Diagnostics;

internal static class Plan {
    [DllImport("powrprof.dll")] static extern uint PowerGetActiveScheme(IntPtr root,out IntPtr p);
    [DllImport("powrprof.dll")] static extern uint PowerSetActiveScheme(IntPtr root,ref Guid guid);
    [DllImport("powrprof.dll")] static extern uint PowerDuplicateScheme(IntPtr root,ref Guid from,out IntPtr p);
    [DllImport("powrprof.dll")] static extern uint PowerDeleteScheme(IntPtr root,ref Guid guid);
    [DllImport("powrprof.dll")] static extern uint PowerWriteFriendlyName(IntPtr root,ref Guid guid,IntPtr sub,IntPtr key,byte[] value,uint len);
    [DllImport("powrprof.dll")] static extern uint PowerReadACValueIndex(IntPtr root,ref Guid guid,ref Guid sub,ref Guid key,out uint value);
    [DllImport("powrprof.dll")] static extern uint PowerReadDCValueIndex(IntPtr root,ref Guid guid,ref Guid sub,ref Guid key,out uint value);
    [DllImport("powrprof.dll")] static extern uint PowerWriteACValueIndex(IntPtr root,ref Guid guid,ref Guid sub,ref Guid key,uint value);
    [DllImport("powrprof.dll")] static extern uint PowerWriteDCValueIndex(IntPtr root,ref Guid guid,ref Guid sub,ref Guid key,uint value);
    [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr mem);
    static readonly IntPtr Z=IntPtr.Zero;
    public static readonly Guid Balanced=new Guid("381b4222-f694-41f0-9685-ff5bb260df2e");
    static readonly Guid CPU=new Guid("54533251-82be-4824-96c1-47b60b740d00");
    static readonly Guid Saver=new Guid("de830923-a562-41af-a086-e3a2c6bad2da");
    static readonly Guid GPU=new Guid("44f3beca-a7c0-460e-9df2-bb8b99e0cba6");
    static readonly Guid PCI=new Guid("501a4d13-42af-4429-9fd1-a8218c268e20");
    static readonly Guid[] Max=Group("75b0ae3f-bce0-45a7-8c89-c9611c25e10");
    static readonly Guid[] Epp=Group("36687f9e-e3a5-4dbf-b1dc-15eb381c686",3);
    static Guid[] Group(string prefix,int first=0){
        return new Guid[]{new Guid(prefix+first),new Guid(prefix+(first+1)),new Guid(prefix+(first+2))};
    }
    static void Check(uint err) { if(err!=0) throw new Win32Exception((int)err); }
    static Guid ReadGuid(IntPtr p) {
        try { return (Guid)Marshal.PtrToStructure(p,typeof(Guid)); } finally {LocalFree(p);}
    }
    public static Guid Current(){
        IntPtr p;Check(PowerGetActiveScheme(Z,out p));return ReadGuid(p);
    }
    public static void Activate(Guid g){
        Check(PowerSetActiveScheme(Z,ref g));
        if(Current()!=g)throw new Exception("电源方案切换未生效");
    }
    public static Guid Clone(){
        IntPtr p;Guid src=Balanced;Check(PowerDuplicateScheme(Z,ref src,out p));Guid g=ReadGuid(p);
        byte[] name=Encoding.Unicode.GetBytes("雷神 aibook 15 · 三档调度\0");
        try{Check(PowerWriteFriendlyName(Z,ref g,Z,Z,name,(uint)name.Length));}
        catch{PowerDeleteScheme(Z,ref g);throw;}
        return g;
    }
    [DllImport("powrprof.dll")] static extern uint PowerReadFriendlyName(IntPtr root,ref Guid guid,IntPtr sub,IntPtr key,byte[] value,ref uint len);
    public static bool Owned(Guid g){
        byte[] buffer=new byte[512];uint len=(uint)buffer.Length;
        uint rc=PowerReadFriendlyName(Z,ref g,Z,Z,buffer,ref len);
        if(rc==2)return false;
        Check(rc);
        return Encoding.Unicode.GetString(buffer,0,(int)len).TrimEnd('\0')=="雷神 aibook 15 · 三档调度";
    }
    public static void Delete(Guid g){
        if(g==Guid.Empty || g==Balanced || Current()==g)throw new Exception("请先切回原电源方案");
        uint rc=PowerDeleteScheme(Z,ref g);if(rc!=2)Check(rc);
    }
    static uint Read(Guid g,bool dc,Guid sub,Guid key){
        uint val;
        Check(dc?PowerReadDCValueIndex(Z,ref g,ref sub,ref key,out val):PowerReadACValueIndex(Z,ref g,ref sub,ref key,out val));return val;
    }
    static bool Set(Guid g,bool dc,Guid sub,Guid key,int value){
        if(Read(g,dc,sub,key)==value)return false;
        Check(dc?PowerWriteDCValueIndex(Z,ref g,ref sub,ref key,(uint)value):PowerWriteACValueIndex(Z,ref g,ref sub,ref key,(uint)value));
        if(Read(g,dc,sub,key)!=value)throw new Exception("回读失败 "+key);
        return true;
    }
    static void Both(Guid g,Guid sub,string key,int ac,int dc){
        Set(g,false,sub,new Guid(key),ac);Set(g,true,sub,new Guid(key),dc);
    }
    public static void Configure(Guid g,bool host){
        Both(g,CPU,"bae08b81-2d5e-4688-ad6a-13243356654b",2,2);
        Both(g,CPU,"be337238-0d82-4146-a960-4f3749d470c7",2,2);
        Both(g,CPU,"0cc5b647-c1df-4637-891a-dec35c318584",0,0);
        Both(g,CPU,"60fbe21b-efd9-49f2-b066-8674d8e9f423",host?0:1,1);
        Both(g,PCI,"ee12f906-d277-404b-b6da-e5fa1a576df5",host?0:1,2);
        Both(g,GPU,"3619c3f2-afb2-4afc-b0e9-e7fef372de36",1,0);
        Set(g,true,new Guid("9596fb26-9850-41fd-ac3e-f7c3c00afd4b"),new Guid("34c7b99f-9a6d-4b3c-8dc7-b6693b78cef4"),2);
        Set(g,true,Saver,new Guid("13d09884-f74e-474a-a852-b6bde8ad03a8"),100);
        Set(g,true,Saver,new Guid("e69653ca-cf7f-4f05-aa73-cb833fa90ad4"),100);
    }
    static readonly Guid Smt=new Guid("b28a6829-c5f7-444e-8f61-10e24e85c532");
    static readonly Guid LongThreads=new Guid("93b8b6dc-0698-4d1c-9ee4-0644e900c85d");
    static readonly Guid ShortTime=new Guid("d92998c2-6a48-49ca-85d4-8cceec294570");
    public static bool Limits(Guid g,Policy state){
        Cap cap=state.Limit;
        bool changed=Set(g,state.DC,CPU,LongThreads,state.LongPolicy);
        changed|=Set(g,state.DC,CPU,ShortTime,state.ShortUs);
        if(!state.DC)changed|=Set(g,false,CPU,Smt,state.SmtPolicy);
        changed|=Set(g,state.DC,CPU,new Guid("0cc5b647-c1df-4637-891a-dec35c318583"),state.MinActive);
        for(int i=0;i<3;i++){
            changed|=Set(g,state.DC,CPU,Max[i],i==0?cap.E:cap.P);
            changed|=Set(g,state.DC,CPU,Epp[i],state.Preference(i));
        }
        return changed;
    }
    public static string Summary(Guid g,bool dc) {
        return String.Format("EPP {0} / {1} / {2}    MHz {3} / {4} / {5}    长线程 {6}  短阈值 {7} us  SMT {8}",
            Read(g,dc,CPU,Epp[0]),Read(g,dc,CPU,Epp[1]),Read(g,dc,CPU,Epp[2]),
            Read(g,dc,CPU,Max[0]),Read(g,dc,CPU,Max[1]),Read(g,dc,CPU,Max[2]),Read(g,dc,CPU,LongThreads),Read(g,dc,CPU,ShortTime),Read(g,dc,CPU,Smt));
    }
}
