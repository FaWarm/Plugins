using System;
using System.IO;
using SolidWorks.Interop.sldworks;
class CrossFrame {
 [STAThread] static void Main(string[] args) {
  string path=Path.GetFullPath(args[1]);
  File.Copy(args[0],path,false);
  var sw=(SldWorks)Activator.CreateInstance(Type.GetTypeFromProgID("SldWorks.Application"));
  if(sw.GetOpenDocumentByName(Path.GetFileName(path))!=null) throw new Exception("duplicate name");
  int e=0,w=0;
  var doc=sw.OpenDoc6(path,3,1,"",ref e,ref w);
  if(doc==null) throw new Exception("open "+e);
  if(!String.Equals(doc.GetPathName(),path,StringComparison.OrdinalIgnoreCase)) throw new Exception("wrong document");
  try {
   var v=(View)((DrawingDoc)doc).GetFirstView();
   while(v!=null && v.Name!="工程图视图11") v=(View)v.GetNextView();
   if(v==null) throw new Exception("missing view");
   double[] p=(double[])v.Position;
   p[1]+=.085;
   v.Position=p;
   doc.ForceRebuild3(false);
   if(!doc.Save3(1,ref e,ref w)) throw new Exception("save "+e);
   Console.WriteLine("saved "+path);
  } finally {sw.CloseDoc(path);}
  foreach(string name in new[]{"RegionScanProbe","CheckProbe"}){
   var proc=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("bin\\"+name+".exe","\""+path+"\" \""+path+"."+name+".txt\""){UseShellExecute=false});
   proc.WaitForExit();
   if(proc.ExitCode!=0)throw new Exception(name);
  }
 }
}

