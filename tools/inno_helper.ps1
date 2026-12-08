#Requires -Version 7.2
# Data-only port of the pinned Inno helper parser. Never executes a PE input.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('extract-template','extract-engine','patch-template')][string]$Command,
    [string]$Template,
    [string]$Engine,
    [string]$SignedHelper,
    [Parameter(Mandatory)][string]$Output
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
if (-not ('HaloBattery.Packaging.InnoHelper' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
namespace HaloBattery.Packaging {
public static class InnoHelper {
 const string TemplateHash="0C94D43E2C0F4D8371A2E1813B5446F3BC85ECE3211DC4A6676159B534BBC483";
 const string HelperHash="388A796580234EFC95F3B1C70AD4CB44BFDDC7BA0F9203BF4902B9929B136F95";
 const int Max=32*1024*1024;
 sealed class Section { public int Offset,Virtual,Rva,Size,Raw; }
 sealed class Layout { public int Optional,Directory; public List<Section> Sections=new List<Section>(); }
 static void Bounds(byte[] b,long at,long length) { if(at<0||length<0||at+length>b.Length)throw new InvalidDataException("Truncated PE field"); }
 static int U16(byte[] b,int at){Bounds(b,at,2);return BitConverter.ToUInt16(b,at);}
 static int U32(byte[] b,int at){Bounds(b,at,4);uint n=BitConverter.ToUInt32(b,at);if(n>int.MaxValue)throw new InvalidDataException("PE value exceeds bounds");return (int)n;}
 static uint Raw32(byte[] b,int at){Bounds(b,at,4);return BitConverter.ToUInt32(b,at);}
 static void Put(byte[] b,int at,int n){Bounds(b,at,4);BitConverter.GetBytes(n).CopyTo(b,at);}
 public static string Hash(byte[] b){return Convert.ToHexString(SHA256.HashData(b)).ToLowerInvariant();}
 static Layout Pe(byte[] b) {
  if(b.Length<64||b.Length>Max||U16(b,0)!=0x5a4d)throw new InvalidDataException("Invalid PE size or DOS header");
  int h=U32(b,60);Bounds(b,h,24);if(Raw32(b,h)!=0x4550)throw new InvalidDataException("Invalid PE header");
  int count=U16(b,h+6),size=U16(b,h+20),opt=checked(h+24);Bounds(b,opt,size);
  if(count<1||count>96)throw new InvalidDataException("Invalid PE section inventory");
  int magic=U16(b,opt),delta=magic==0x10b?96:magic==0x20b?112:-1;
  if(delta<0||delta+40>size)throw new InvalidDataException("Invalid PE optional header");
  var result=new Layout{Optional=opt,Directory=opt+delta};int table=checked(opt+size);Bounds(b,table,count*40);
  for(int i=0;i<count;i++){
   int at=table+i*40;var s=new Section{Offset=at,Virtual=U32(b,at+8),Rva=U32(b,at+12),Size=U32(b,at+16),Raw=U32(b,at+20)};
   if(s.Size>0&&(s.Raw<table+count*40||(long)s.Raw+s.Size>b.Length))throw new InvalidDataException("Invalid PE section bounds");result.Sections.Add(s);
  }return result;
 }
 static int Map(Layout p,int rva,int size){int found=-1;foreach(var s in p.Sections)if(s.Rva<=rva&&(long)rva+size<=(long)s.Rva+s.Size){if(found>=0)throw new InvalidDataException("Overlapping resource RVA");found=checked(s.Raw+rva-s.Rva);}if(found<0)throw new InvalidDataException("Unmapped resource RVA");return found;}
 static int ResourceBound(byte[] b,int root,int size,int relative,int length){if(relative<0||length<0||(long)relative+length>size)throw new InvalidDataException("Resource escapes directory");int at=checked(root+relative);Bounds(b,at,length);return at;}
 static uint Child(byte[] b,int root,int size,int relative,object wanted,bool named){
  int at=ResourceBound(b,root,size,relative,16),total=U16(b,at+12)+U16(b,at+14);if(total>4096)throw new InvalidDataException("Excessive resource entries");ResourceBound(b,root,size,checked(relative+16),total*8);
  int matches=0;uint result=0;
  for(int i=0;i<total;i++){
   uint name=Raw32(b,at+16+i*8),target=Raw32(b,at+20+i*8);bool isName=(name&0x80000000)!=0;object value;
   if(isName){int rel=(int)(name&0x7fffffff),len=U16(b,ResourceBound(b,root,size,rel,2));int text=ResourceBound(b,root,size,checked(rel+2),checked(len*2));value=new UnicodeEncoding(false,false,true).GetString(b,text,len*2);}else value=(int)name;
   if(isName==named&&value.Equals(wanted)){matches++;result=target;}
  }if(matches!=1)throw new InvalidDataException("Missing or duplicate helper resource");return result;
 }
 static byte[] Extract(byte[] b,out int entry){
  var p=Pe(b);int rva=U32(b,p.Directory+16),size=U32(b,p.Directory+20),root=Map(p,rva,size);
  uint kind=Child(b,root,size,0,10,false);if((kind&0x80000000)==0)throw new InvalidDataException("Invalid resource type directory");
  uint name=Child(b,root,size,(int)(kind&0x7fffffff),"HELPER_EXE_AMD64",true);if((name&0x80000000)==0)throw new InvalidDataException("Invalid resource name directory");
  uint lang=Child(b,root,size,(int)(name&0x7fffffff),1033,false);if((lang&0x80000000)!=0)throw new InvalidDataException("Invalid resource data entry");
  entry=ResourceBound(b,root,size,(int)lang,16);int length=U32(b,entry+4);if(length<512||length>1024*1024)throw new InvalidDataException("Invalid helper size");
  int raw=Map(p,U32(b,entry),length);var helper=new byte[length];Buffer.BlockCopy(b,raw,helper,0,length);return helper;
 }
 static byte[] Pinned(byte[] b,out int entry){if(!Hash(b).Equals(TemplateHash,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Template does not match pinned Inno 6.7.4 Setup.e32");var helper=Extract(b,out entry);if(helper.Length!=6144||!Hash(helper).Equals(HelperHash,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Unexpected pinned helper");return helper;}
 static void Equivalent(byte[] original,byte[] signed){
  var a=Pe(original);var b=Pe(signed);if(a.Optional!=b.Optional||a.Directory!=b.Directory)throw new InvalidDataException("Signed helper headers changed");
  int address=U32(signed,b.Directory+32),size=U32(signed,b.Directory+36);if(address!=original.Length||size<8||size>1024*1024||(long)address+size!=signed.Length)throw new InvalidDataException("Helper lacks exact appended certificate");
  for(int i=0;i<original.Length;i++){if(i>=a.Optional+64&&i<a.Optional+68||i>=a.Directory+32&&i<a.Directory+40)continue;if(original[i]!=signed[i])throw new InvalidDataException("Signed helper executable changed");}
 }
 public static byte[] Run(string command,byte[] source,byte[] signed){
  int entry;if(command=="extract-template")return Pinned(source,out entry);if(command=="extract-engine"){var h=Extract(source,out entry);Pe(h);return h;}
  if(command!="patch-template"||signed==null)throw new InvalidDataException("Invalid command or missing signed helper");
  var original=Pinned(source,out entry);Equivalent(original,signed);var p=Pe(source);var last=p.Sections[p.Sections.Count-1];
  if(Encoding.ASCII.GetString(source,last.Offset,8)!=".rsrc\0\0\0"||(long)last.Raw+last.Size!=source.Length)throw new InvalidDataException("Template resource section is not final");
  for(int i=0;i<p.Sections.Count-1;i++){var s=p.Sections[i];if((long)s.Rva+Math.Max(s.Size,s.Virtual)>last.Rva)throw new InvalidDataException("Overlapping final resource section");}
  if(U32(source,p.Directory+32)!=0||U32(source,p.Directory+36)!=0||U32(source,p.Optional+36)!=512||U32(source,p.Optional+32)!=4096)throw new InvalidDataException("Unexpected template signature or alignment");
  int virt=checked(source.Length-last.Raw+signed.Length),raw=checked((virt+511)/512*512);var output=new byte[checked(last.Raw+raw)];source.CopyTo(output,0);signed.CopyTo(output,source.Length);
  Put(output,entry,checked(last.Rva+source.Length-last.Raw));Put(output,entry+4,signed.Length);Put(output,last.Offset+8,virt);Put(output,last.Offset+16,raw);
  Put(output,p.Optional+56,checked((last.Rva+virt+4095)/4096*4096));Put(output,p.Directory+20,virt);Put(output,p.Optional+8,checked(U32(source,p.Optional+8)+raw-last.Size));
  var round=Extract(output,out entry);if(!round.AsSpan().SequenceEqual(signed))throw new InvalidDataException("Patched resource did not round trip");return output;
 }
}}
'@
}
function Read-RegularBytes([string]$Path) {
    if (-not $Path) { throw 'Missing input path' }
    $full=[IO.Path]::GetFullPath($Path)
    for($cursor=$full;$cursor;$cursor=[IO.Path]::GetDirectoryName($cursor)) {
        $item=Get-Item -LiteralPath $cursor -Force
        if($item.Attributes -band [IO.FileAttributes]::ReparsePoint){throw "Reparse input: $cursor"}
    }
    $file=Get-Item -LiteralPath $full
    if($file.PSIsContainer -or $file.Length -gt 32MB){throw 'Invalid input file'}
    return ,([IO.File]::ReadAllBytes($full))
}
$source=Read-RegularBytes $(if($Command -eq 'extract-engine'){$Engine}else{$Template})
$signed=if($Command -eq 'patch-template'){Read-RegularBytes $SignedHelper}else{$null}
$result=[HaloBattery.Packaging.InnoHelper]::Run($Command,$source,$signed)
$outputPath=[IO.Path]::GetFullPath($Output)
for($cursor=$outputPath;$cursor;$cursor=[IO.Path]::GetDirectoryName($cursor)) {
    $item=Get-Item -LiteralPath $cursor -Force -ErrorAction SilentlyContinue
    if($item -and ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)){throw "Reparse output: $cursor"}
}
$stream=[IO.File]::Open($outputPath,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None)
try{$stream.Write($result,0,$result.Length)}finally{$stream.Dispose()}
@{source_sha256=[HaloBattery.Packaging.InnoHelper]::Hash($source);output_sha256=[HaloBattery.Packaging.InnoHelper]::Hash($result);output_size=$result.Length}|ConvertTo-Json -Compress
