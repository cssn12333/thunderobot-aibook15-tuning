using System;
using System.Runtime.InteropServices;
public sealed class PackageMeter:IDisposable {
 [DllImport("pdh.dll")] static extern uint PdhOpenQueryW(IntPtr file,IntPtr user,out IntPtr q);
 [DllImport("pdh.dll",CharSet=CharSet.Unicode)] static extern uint PdhAddEnglishCounterW(IntPtr q,string path,IntPtr user,out IntPtr c);
 [DllImport("pdh.dll")] static extern uint PdhCollectQueryData(IntPtr q);
 [DllImport("pdh.dll")] static extern uint PdhGetRawCounterValue(IntPtr c,IntPtr type,out Raw val);
 [DllImport("pdh.dll")] static extern uint PdhCloseQuery(IntPtr q);
 [StructLayout(LayoutKind.Sequential)] struct Raw {public uint status,lo,hi; public long value,baseValue;public uint count;}
 IntPtr q,c;
 public PackageMeter(){
  if(PdhOpenQueryW(IntPtr.Zero,IntPtr.Zero,out q)!=0)return;
  PdhAddEnglishCounterW(q,@"\Energy Meter(RAPL_Package0_PKG)\Power",IntPtr.Zero,out c);
 }
 public long LastBase; public long Read(){
  Raw v;
  if(c==IntPtr.Zero||PdhCollectQueryData(q)!=0||PdhGetRawCounterValue(c,IntPtr.Zero,out v)!=0||v.status>1)return -1;
  LastBase=v.baseValue; return v.value;
 }
 public void Dispose(){if(q!=IntPtr.Zero) PdhCloseQuery(q); q=IntPtr.Zero;c=IntPtr.Zero;}
}
