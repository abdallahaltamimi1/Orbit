using System.IO.Compression;
using System.Xml.Linq;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using Orbit.Web.Ai.TeacherStudio;
var root=@"C:\Projects\ORBIT\ORBIT-MVC\docs\lesson-template-localized-20261216";
var output=Path.Combine(root,"isolated-export-validation");Directory.CreateDirectory(output);
var config=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{
 ["Orbit:TeacherStudio:PreparationTemplate:Localized:ArPath"]=Path.Combine(root,"lesson-preparation-ar.docx"),
 ["Orbit:TeacherStudio:PreparationTemplate:Localized:EnPath"]=Path.Combine(root,"lesson-preparation-en.docx")}).Build();
var exporter=new LessonPreparationTemplate(config,new Env(@"C:\Projects\ORBIT\ORBIT-MVC\Orbit.Web"),NullLogger<LessonPreparationTemplate>.Instance);
XNamespace w="http://schemas.openxmlformats.org/wordprocessingml/2006/main";
static Dictionary<string,string> Fields(byte[] bytes,XNamespace w){using var mem=new MemoryStream(bytes);using var z=new ZipArchive(mem,ZipArchiveMode.Read);using var stream=z.GetEntry("word/document.xml")!.Open();var doc=XDocument.Load(stream);return doc.Descendants(w+"sdt").Where(s=>s.Element(w+"sdtPr")?.Element(w+"tag")!=null).ToDictionary(s=>s.Element(w+"sdtPr")!.Element(w+"tag")!.Attribute(w+"val")!.Value.Replace("orbit.",""),s=>string.Concat(s.Element(w+"sdtContent")?.Descendants(w+"t").Select(t=>t.Value)??[]));}
var inputs=Directory.GetFiles(root,"sample-*.docx")
 .Concat(Directory.GetFiles(@"C:\Users\user\AppData\Local\Temp\orbit-libreoffice-eval-20261216\fixtures","candidate-*.docx")).ToArray();
var failures=0;
foreach(var input in inputs){var name=Path.GetFileName(input);var lang=name.Contains("-ar-")?"ar":"en";var before=Fields(File.ReadAllBytes(input),w);
 var result=exporter.FillLocalized(before,lang)??throw new Exception("Localized fill rejected: "+name);
 var after=Fields(result,w);if(after.Count!=23||after.Keys.Distinct().Count()!=23)throw new Exception("Contract count: "+name);
 foreach(var field in before.Keys){var normalized=after[field].Replace("\u2066","").Replace("\u2069","");if(normalized!=before[field]){Console.WriteLine("MISMATCH "+name+" "+field);failures++;}}
 File.WriteAllBytes(Path.Combine(output,name),result);Console.WriteLine(name+" "+lang+" controls="+after.Count);
}
if(exporter.FillLocalized(new Dictionary<string,string>(),"fr") is not null)throw new Exception("Unsupported language accepted");
var onlyArabic=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{
 ["Orbit:TeacherStudio:PreparationTemplate:Localized:ArPath"]=Path.Combine(root,"lesson-preparation-ar.docx")}).Build();
var noFallback=new LessonPreparationTemplate(onlyArabic,new Env(@"C:\Projects\ORBIT\ORBIT-MVC\Orbit.Web"),NullLogger<LessonPreparationTemplate>.Instance);
if(noFallback.FillLocalized(new Dictionary<string,string>(),"en") is not null)throw new Exception("Opposite-language fallback accepted");
Console.WriteLine($"cases={inputs.Length} fieldDifferences={failures} unsupportedLanguage=blocked oppositeLanguageFallback=blocked");
if(failures>0)Environment.ExitCode=1;
sealed class Env(string root):IWebHostEnvironment{public string EnvironmentName{get;set;}="Development";public string ApplicationName{get;set;}="Orbit.Web";public string WebRootPath{get;set;}=Path.Combine(root,"wwwroot");public IFileProvider WebRootFileProvider{get;set;}=new PhysicalFileProvider(Path.Combine(root,"wwwroot"));public string ContentRootPath{get;set;}=root;public IFileProvider ContentRootFileProvider{get;set;}=new PhysicalFileProvider(root);}
