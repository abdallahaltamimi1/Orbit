using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
var root=@"C:\Projects\ORBIT\ORBIT-MVC\docs\lesson-template-localized-20261216";
var files=new[]{@"C:\Projects\ORBIT\ORBIT-MVC\docs\lesson-template-proposal-20261216\lesson-preparation-optimized-candidate.docx",Path.Combine(root,"lesson-preparation-ar.docx"),Path.Combine(root,"lesson-preparation-en.docx"),
 Path.Combine(root,"isolated-export-validation","sample-ar-bidi-math.docx"),Path.Combine(root,"isolated-export-validation","sample-en-bidi-math.docx")};
var validator=new OpenXmlValidator();
foreach(var file in files){using var doc=WordprocessingDocument.Open(file,false);var errors=validator.Validate(doc).ToList();Console.WriteLine(Path.GetFileName(file)+" errors="+errors.Count+" codes="+string.Join(',',errors.Select(e=>e.Id).Distinct()));foreach(var e in errors.Take(3))Console.WriteLine(e.Description+" @ "+e.Path?.XPath);}

