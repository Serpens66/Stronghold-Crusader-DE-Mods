import ghidra.app.script.GhidraScript;
import ghidra.program.database.mem.FileBytes;
import ghidra.program.model.symbol.Reference;
import ghidra.program.model.listing.Function;
import java.nio.file.*;
import java.io.*;
public class ExtractHDFacts extends GhidraScript {
 private String j(String s){ return "\""+s.replace("\\","\\\\").replace("\"","\\\"").replace("\n","\\n").replace("\r","\\r")+"\""; }
 public void run() throws Exception {
  String[] a=getScriptArgs(); StringBuilder b=new StringBuilder();
  b.append("{\"program\":").append(j(currentProgram.getName())).append(",\"imageBase\":").append(j(currentProgram.getImageBase().toString())).append(",\"originalSha256\":").append(j(currentProgram.getExecutableSHA256())).append(",\"format\":").append(j(currentProgram.getExecutableFormat())).append(",\"fileBytes\":[");
  int count=0;
  for(FileBytes fb:currentProgram.getMemory().getAllFileBytes()) {
   if(count++>0)b.append(",");b.append("{\"filename\":").append(j(fb.getFilename())).append(",\"bytes\":").append(fb.getSize()).append("}");
   if(count==1)try(OutputStream out=new FileOutputStream(a[1])){ byte[] buf=new byte[262144]; long off=0;while(off<fb.getSize()){int n=(int)Math.min(buf.length,fb.getSize()-off);int got=fb.getOriginalBytes(off,buf,0,n);if(got<=0)throw new IOException("short FileBytes read");out.write(buf,0,got);off+=got;}}
  }
  b.append("],\"allocatorReferences\":[");count=0;
  for(Reference ref:getReferencesTo(toAddr(0x004a9510L))){if(count++>0)b.append(",");Function f=getFunctionContaining(ref.getFromAddress());b.append("{\"from\":").append(j(ref.getFromAddress().toString())).append(",\"kind\":").append(j(ref.getReferenceType().toString())).append(",\"function\":").append(j(f==null?"":f.getName())).append("}");}
  b.append("]}");Files.writeString(Path.of(a[0]),b.toString());println("HD_EXPORT_DONE "+count+" allocator references");
 }
}
