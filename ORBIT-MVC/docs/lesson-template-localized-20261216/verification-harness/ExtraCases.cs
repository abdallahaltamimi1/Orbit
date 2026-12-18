using System.IO.Compression;
using System.Xml.Linq;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using Orbit.Web.Ai.TeacherStudio;
var root=@"C:\Projects\ORBIT\ORBIT-MVC\docs\lesson-template-localized-20261216";
var src=Path.Combine(root,"sample-ar-typical.docx");
XNamespace w="http://schemas.openxmlformats.org/wordprocessingml/2006/main";
using var z=ZipFile.OpenRead(src);using var stream=z.GetEntry("word/document.xml")!.Open();var doc=XDocument.Load(stream);
var values=doc.Descendants(w+"sdt").Where(s=>s.Element(w+"sdtPr")?.Element(w+"tag")!=null).ToDictionary(s=>s.Element(w+"sdtPr")!.Element(w+"tag")!.Attribute(w+"val")!.Value.Replace("orbit.",""),s=>string.Concat(s.Element(w+"sdtContent")?.Descendants(w+"t").Select(t=>t.Value)??[]));
var config=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{["Orbit:TeacherStudio:PreparationTemplate:Localized:ArPath"]=Path.Combine(root,"lesson-preparation-ar.docx")}).Build();
var exporter=new LessonPreparationTemplate(config,new Env(@"C:\Projects\ORBIT\ORBIT-MVC\Orbit.Web"),NullLogger<LessonPreparationTemplate>.Instance);
var cases=new Dictionary<string,string>{
 ["term-middle"]="يفسر مفهوم energy transfer في النظام، ثم يشرح النتيجة بدقة.",
 ["formula-middle"]="يطبق (−2.5 m/s) / (3.0 × 10² s) ثم يفسر النتيجة بوحداتها.",
 ["fraction-middle"]="يحسب ½ × (3.5 m) ويقارنها مع 1/3 m، ثم يراجع الحل.",
 ["science-end"]="يفسر العلاقة بين القوة والإزاحة: F = −2.5 × 10³ N."
};
var dir=Path.Combine(root,"isolated-export-validation");
foreach(var (name,text) in cases){var v=values.ToDictionary(x=>x.Key,x=>x.Value);v["PriorKnowledge"]=text;var bytes=exporter.FillLocalized(v,"ar")??throw new Exception("Fill failed");File.WriteAllBytes(Path.Combine(dir,"extra-ar-"+name+".docx"),bytes);Console.WriteLine(name);}
sealed class Env(string root):IWebHostEnvironment{public string EnvironmentName{get;set;}="Development";public string ApplicationName{get;set;}="Orbit.Web";public string WebRootPath{get;set;}=Path.Combine(root,"wwwroot");public IFileProvider WebRootFileProvider{get;set;}=new PhysicalFileProvider(Path.Combine(root,"wwwroot"));public string ContentRootPath{get;set;}=root;public IFileProvider ContentRootFileProvider{get;set;}=new PhysicalFileProvider(root);}
