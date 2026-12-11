using System.IO.Compression;
using System.Security;
using System.Text;

namespace WorkflowEngine.Infrastructure;

/// <summary>Writes small Word, PowerPoint and Excel files. Each one is a ZIP file with a few XML parts.</summary>
public static class OfficeFiles
{
    private const string Types = "application/vnd.openxmlformats-officedocument.";
    private const string Rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private const string Drawing = "http://schemas.openxmlformats.org/drawingml/2006/main";

    public static (string MediaType, byte[] Content)? Create(string format, string title, string content) => format switch
    {
        "docx" => (Types + "wordprocessingml.document", Word(title, content)),
        "pptx" => (Types + "presentationml.presentation", PowerPoint(title, content)),
        "xlsx" => (Types + "spreadsheetml.sheet", Excel(title, content)),
        _ => null
    };

    private static byte[] Word(string title, string content)
    {
        var paragraphs = string.Concat(Lines(content).Select(line => $"<w:p><w:r><w:t xml:space=\"preserve\">{line}</w:t></w:r></w:p>"));
        return Package("word/document.xml", ("word/document.xml", "wordprocessingml.document.main+xml",
            """<w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"><w:body>"""
            + $"""<w:p><w:r><w:rPr><w:b/><w:sz w:val="36"/></w:rPr><w:t xml:space="preserve">{Escape(title)}</w:t></w:r></w:p>"""
            + paragraphs + "</w:body></w:document>", []));
    }

    /// <summary>The title goes in A1 and each line of the content in its own row.</summary>
    private static byte[] Excel(string title, string content)
    {
        const string main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        var rows = string.Concat(Lines(content).Prepend(Escape(title)).Select((line, index) =>
            $"""<row r="{index + 1}"><c r="A{index + 1}" t="inlineStr"><is><t xml:space="preserve">{line}</t></is></c></row>"""));
        return Package("xl/workbook.xml",
            ("xl/workbook.xml", "spreadsheetml.sheet.main+xml",
                $"""<workbook xmlns="{main}" xmlns:r="{Rel}"><sheets><sheet name="Sheet1" sheetId="1" r:id="rId1"/></sheets></workbook>""",
                ["worksheet:worksheets/sheet1.xml"]),
            ("xl/worksheets/sheet1.xml", "spreadsheetml.worksheet+xml",
                $"""<worksheet xmlns="{main}"><sheetData>{rows}</sheetData></worksheet>""", []));
    }

    private static byte[] PowerPoint(string title, string content)
    {
        const string group = """<p:nvGrpSpPr><p:cNvPr id="1" name=""/><p:cNvGrpSpPr/><p:nvPr/></p:nvGrpSpPr><p:grpSpPr/>""";
        const string inherit = "<p:clrMapOvr><a:masterClrMapping/></p:clrMapOvr>";
        const string colors = """<p:clrMap bg1="lt1" tx1="dk1" bg2="lt2" tx2="dk2" accent1="accent1" accent2="accent2" """
            + """accent3="accent3" accent4="accent4" accent5="accent5" accent6="accent6" hlink="hlink" folHlink="folHlink"/>""";
        var names = $"xmlns:p=\"http://schemas.openxmlformats.org/presentationml/2006/main\" xmlns:a=\"{Drawing}\" xmlns:r=\"{Rel}\"";

        string Shape(int id, string name, string placeholder, int top, int height, string paragraphs) =>
            $"""<p:sp><p:nvSpPr><p:cNvPr id="{id}" name="{name}"/><p:cNvSpPr/><p:nvPr><p:ph {placeholder}/></p:nvPr></p:nvSpPr>"""
            + $"""<p:spPr><a:xfrm><a:off x="600000" y="{top}"/><a:ext cx="10900000" cy="{height}"/></a:xfrm>"""
            + $"""<a:prstGeom prst="rect"><a:avLst/></a:prstGeom></p:spPr><p:txBody><a:bodyPr/><a:lstStyle/>{paragraphs}</p:txBody></p:sp>""";
        string Text(string line, int size) => $"""<a:p><a:r><a:rPr lang="en-US" sz="{size}"/><a:t>{line}</a:t></a:r></a:p>""";
        string Frame(string tag, string shapes, string after) =>
            $"<p:{tag} {names}><p:cSld><p:spTree>{group}{shapes}</p:spTree></p:cSld>{after}</p:{tag}>";

        var slide = Shape(2, "Title", "type=\"title\"", 400000, 1200000, Text(Escape(title), 3600))
            + Shape(3, "Content", "idx=\"1\"", 1800000, 4500000, string.Concat(Lines(content).Select(line => Text(line, 2000))));
        return Package("ppt/presentation.xml",
            ("ppt/presentation.xml", "presentationml.presentation.main+xml",
                $"""<p:presentation {names}><p:sldMasterIdLst><p:sldMasterId id="2147483648" r:id="rId1"/></p:sldMasterIdLst>"""
                + """<p:sldIdLst><p:sldId id="256" r:id="rId2"/></p:sldIdLst><p:sldSz cx="12192000" cy="6858000"/>"""
                + """<p:notesSz cx="6858000" cy="9144000"/></p:presentation>""",
                ["slideMaster:slideMasters/slideMaster1.xml", "slide:slides/slide1.xml"]),
            ("ppt/slideMasters/slideMaster1.xml", "presentationml.slideMaster+xml",
                Frame("sldMaster", "", colors + """<p:sldLayoutIdLst><p:sldLayoutId id="2147483649" r:id="rId1"/></p:sldLayoutIdLst>"""),
                ["slideLayout:../slideLayouts/slideLayout1.xml", "theme:../theme/theme1.xml"]),
            ("ppt/slideLayouts/slideLayout1.xml", "presentationml.slideLayout+xml", Frame("sldLayout", "", inherit),
                ["slideMaster:../slideMasters/slideMaster1.xml"]),
            ("ppt/slides/slide1.xml", "presentationml.slide+xml", Frame("sld", slide, inherit), ["slideLayout:../slideLayouts/slideLayout1.xml"]),
            ("ppt/theme/theme1.xml", "theme+xml", Theme(), []));
    }

    private static string Theme()
    {
        string[] names = ["dk1", "lt1", "dk2", "lt2", "accent1", "accent2", "accent3", "accent4", "accent5", "accent6", "hlink", "folHlink"];
        string[] values = ["14203A", "FFFFFF", "56627A", "EDF1F7", "2454E6", "0B8A5F", "D25B08", "7447D6", "087DB4", "C92A2A", "2454E6", "7447D6"];
        const string font = """<a:latin typeface="Calibri"/><a:ea typeface=""/><a:cs typeface=""/>""";
        const string fill = """<a:solidFill><a:schemeClr val="phClr"/></a:solidFill>""";
        var colors = string.Concat(names.Zip(values, (name, value) => $"""<a:{name}><a:srgbClr val="{value}"/></a:{name}>"""));
        var lines = string.Concat(Enumerable.Repeat($"""<a:ln w="9525">{fill}</a:ln>""", 3));
        var effects = string.Concat(Enumerable.Repeat("<a:effectStyle><a:effectLst/></a:effectStyle>", 3));
        return $"""<a:theme xmlns:a="{Drawing}" name="Workflow Engine"><a:themeElements><a:clrScheme name="Colors">{colors}</a:clrScheme>"""
            + $"""<a:fontScheme name="Fonts"><a:majorFont>{font}</a:majorFont><a:minorFont>{font}</a:minorFont></a:fontScheme>"""
            + $"""<a:fmtScheme name="Format"><a:fillStyleLst>{fill}{fill}{fill}</a:fillStyleLst><a:lnStyleLst>{lines}</a:lnStyleLst>"""
            + $"""<a:effectStyleLst>{effects}</a:effectStyleLst><a:bgFillStyleLst>{fill}{fill}{fill}</a:bgFillStyleLst></a:fmtScheme>"""
            + "</a:themeElements></a:theme>";
    }

    /// <summary>Each part lists its relationships as "type:target", numbered rId1, rId2 and so on.</summary>
    private static byte[] Package(string main, params (string Path, string Type, string Xml, string[] Links)[] parts)
    {
        using var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            void Write(string path, string xml)
            {
                using var writer = new StreamWriter(zip.CreateEntry(path).Open(), new UTF8Encoding(false));
                writer.Write("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?>""" + xml);
            }
            void Relate(string path, IEnumerable<string> links) => Write(path,
                """<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">"""
                + string.Concat(links.Select((link, index) =>
                    $"""<Relationship Id="rId{index + 1}" Type="{Rel}/{link.Split(':')[0]}" Target="{link.Split(':')[1]}"/>"""))
                + "</Relationships>");

            Write("[Content_Types].xml", """<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">"""
                + """<Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>"""
                + string.Concat(parts.Select(part => $"""<Override PartName="/{part.Path}" ContentType="{Types}{part.Type}"/>""")) + "</Types>");
            Relate("_rels/.rels", ["officeDocument:" + main]);
            foreach (var (path, _, xml, links) in parts)
            {
                Write(path, xml);
                var slash = path.LastIndexOf('/');
                if (links.Length > 0) Relate($"{path[..slash]}/_rels/{path[(slash + 1)..]}.rels", links);
            }
        }
        return output.ToArray();
    }

    private static IEnumerable<string> Lines(string text) => text.ReplaceLineEndings("\n").Split('\n').Select(Escape);

    /// <summary>XML cannot hold most control characters.</summary>
    private static string Escape(string text) => SecurityElement.Escape(string.Concat(text.EnumerateRunes()
        .Where(rune => rune.Value is 9 or (>= 32 and not (0xFFFE or 0xFFFF))).Select(rune => rune.ToString())));
}
