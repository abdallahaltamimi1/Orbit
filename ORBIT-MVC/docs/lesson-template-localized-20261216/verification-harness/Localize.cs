using System.IO.Compression;
using System.Xml.Linq;

var source = @"C:\Users\user\AppData\Local\Temp\orbit-localized-template-eval-20261216\base-blank.docx";
var output = @"C:\Projects\ORBIT\ORBIT-MVC\docs\lesson-template-localized-20261216";
Directory.CreateDirectory(output);
XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
var en = new Dictionary<string,string> {
 ["خطة الدرس"]="Lesson Plan", ["المبحث:"]="Subject:", ["عنوان الوحدة:"]="Unit title:", ["موضوع الدرس:"]="Lesson topic:",
 ["عدد الحصص:"]="Number of periods:", ["التعلم القبلي:"]="Prior learning:", ["النتاجات التعليمية"]="Learning outcomes",
 ["الصف/الشعبة"]="Grade / section", ["عدد الغياب/العدد الكلي"]="Absent / total", ["ترتيب الحصة/الحصص"]="Lesson period / periods",
 ["اليوم والتاريخ:"]="Day and date:", ["مراحل الحصة"]="Lesson stages", ["دور المعلم "]="Teacher action",
 ["دور المتعلم"]="Learner action", ["الزمن للمرحلة"]="Stage duration", ["1- التهيئة والاندماج"]="1. Engagement",
 ["2- الشرح والتفصيل"]="2. Explanation", [" مع مراعاة مستويات الطلبة (التعليم المتمايز)"]=" (differentiated instruction)",
 ["3- التوسع ودعم التميز "]="3. Elaboration and extension", ["تأكيد التعلم (الغلق)"]="4. Closing and learning check",
 ["التأمل الذاتي : حول عمليتي التعلم والتعليم"]="Self-reflection on teaching and learning",
 ["اسم المعلم وتوقيعه :                                     "]="Teacher name and signature: ",
 ["    توقيع المشرف التربوي :                               "]="Supervisor signature: ",
 ["                      مدير المدرسة:"]="School principal: ", [": "]=" : "
};
var removeEn = new HashSet<string>{"Teacher Action","Learner Action","Engagement","Explanation","Elaboration","Closing","Self-Reflection on Learning and Teaching"};
foreach (var language in new[]{"ar","en"}) {
  var target = Path.Combine(output,$"lesson-preparation-{language}.docx");
  File.Copy(source,target,true);
  using var zip = ZipFile.Open(target,ZipArchiveMode.Update);
  var entry=zip.GetEntry("word/document.xml")!;
  XDocument doc;
  using (var stream=entry.Open()) doc=XDocument.Load(stream);
  foreach (var text in doc.Descendants(w+"t").Where(t=>!t.Ancestors(w+"sdt").Any())) {
    var value=text.Value;
    if (language=="ar") { if(removeEn.Contains(value)) text.Value=""; }
    else { if(en.TryGetValue(value,out var translated)) text.Value=translated; else if(removeEn.Contains(value)) text.Value=""; }
  }
  foreach (var table in doc.Descendants(w+"tbl")) {
    var pr=table.Element(w+"tblPr");
    if(language=="en") pr?.Element(w+"bidiVisual")?.Remove();
    else if(pr!=null && pr.Element(w+"bidiVisual")==null) pr.Add(new XElement(w+"bidiVisual"));
  }
  foreach (var p in doc.Descendants(w+"p")) {
    var pr=p.Element(w+"pPr");
    if(pr==null){pr=new XElement(w+"pPr");p.AddFirst(pr);}
    pr.Element(w+"bidi")?.Remove();
    var bidi=new XElement(w+"bidi",new XAttribute(w+"val",language=="ar"?"1":"0"));
    var spacing=pr.Element(w+"spacing");
    if(spacing!=null) spacing.AddBeforeSelf(bidi); else if(pr.Element(w+"rPr") is {} paraRuns) paraRuns.AddBeforeSelf(bidi); else pr.Add(bidi);
    pr.Element(w+"jc")?.Remove();
    var alignment=new XElement(w+"jc",new XAttribute(w+"val",language=="ar"?"right":"left"));
    if(pr.Element(w+"rPr") is {} paraProperties) paraProperties.AddBeforeSelf(alignment); else pr.Add(alignment);
  }
  foreach(var r in doc.Descendants(w+"r")) {
    var pr=r.Element(w+"rPr"); if(pr==null){pr=new XElement(w+"rPr");r.AddFirst(pr);}
    pr.Element(w+"rtl")?.Remove();
    var rtl=new XElement(w+"rtl",new XAttribute(w+"val",language=="ar"?"1":"0"));
    if(pr.Elements().FirstOrDefault(e=>e.Name==w+"cs"||e.Name==w+"em"||e.Name==w+"lang") is {} later) later.AddBeforeSelf(rtl); else pr.Add(rtl);
    var lang=pr.Element(w+"lang"); if(lang==null){lang=new XElement(w+"lang");pr.Add(lang);}
    lang.SetAttributeValue(w+"val",language=="ar"?"ar-JO":"en-US");
    lang.SetAttributeValue(w+"bidi",language=="ar"?"ar-JO":"en-US");
  }
  var xml=doc.ToString(SaveOptions.DisableFormatting);
  entry.Delete(); var replacement=zip.CreateEntry("word/document.xml",CompressionLevel.Optimal);
  using(var writer=new StreamWriter(replacement.Open())) writer.Write(xml);
  Console.WriteLine(target);
}

