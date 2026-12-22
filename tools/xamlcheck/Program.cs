// Flags XAML in the apps that uses Windows.UI.Xaml types/properties newer than the phone (W10M 1709 = UniversalApiContract v4, SDK 15063).
// Reads contract versions from the SDK's UniversalApiContract winmd. Usage: xamlcheck <winmd> <appsDir> [maxVersion=4]
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Xml.Linq;

var winmd = args[0]; var root = args[1]; int max = args.Length > 2 ? int.Parse(args[2]) : 4;
using var fs = File.OpenRead(winmd);
using var pe = new PEReader(fs);
var md = pe.GetMetadataReader();

string Name(TypeDefinitionHandle h) { var t = md.GetTypeDefinition(h); return md.GetString(t.Namespace) + "." + md.GetString(t.Name); }
int Contract(CustomAttributeHandleCollection attrs)
{
    int best = -1;
    foreach (var ah in attrs)
    {
        var a = md.GetCustomAttribute(ah);
        string an = "";
        if (a.Constructor.Kind == HandleKind.MemberReference)
        {
            var mr = md.GetMemberReference((MemberReferenceHandle)a.Constructor);
            if (mr.Parent.Kind == HandleKind.TypeReference) an = md.GetString(md.GetTypeReference((TypeReferenceHandle)mr.Parent).Name);
        }
        if (an != "ContractVersionAttribute") continue;
        var blob = md.GetBlobReader(a.Value);
        blob.ReadUInt16();
        // (Type contract, uint version) or (string contract, uint version)
        try
        {
            var s = blob.ReadSerializedString();
            uint v = blob.ReadUInt32();
            if (s != null && s.Contains("UniversalApiContract")) best = (int)(v >> 16);
        }
        catch { }
    }
    return best;
}

var classVer = new Dictionary<string, int>();         // "TimePicker" -> version (Windows.UI.Xaml.* only, short name)
var baseOf = new Dictionary<string, string>();
var propVer = new Dictionary<(string, string), int>(); // (class, prop) -> lowest version declaring it
foreach (var h in md.TypeDefinitions)
{
    var t = md.GetTypeDefinition(h);
    string ns = md.GetString(t.Namespace), n = md.GetString(t.Name);
    if (!ns.StartsWith("Windows.UI.Xaml")) continue;
    int v = Contract(t.GetCustomAttributes());
    bool isInterface = (t.Attributes & System.Reflection.TypeAttributes.Interface) != 0;
    if (!isInterface)
    {
        if (v >= 0) classVer[n] = v;
        if (!t.BaseType.IsNil && t.BaseType.Kind == HandleKind.TypeReference) baseOf[n] = md.GetString(md.GetTypeReference((TypeReferenceHandle)t.BaseType).Name);
        else if (!t.BaseType.IsNil && t.BaseType.Kind == HandleKind.TypeDefinition) baseOf[n] = md.GetString(md.GetTypeDefinition((TypeDefinitionHandle)t.BaseType).Name);
        continue;
    }
    if (v < 0) continue;
    // I{Class}{N}, I{Class}Statics{N}, I{Class}Overrides{N}, I{Class}Protected{N}
    string cls = n.Substring(1).TrimEnd('0','1','2','3','4','5','6','7','8','9');
    foreach (var suf in new[] { "Statics", "Overrides", "Protected", "Factory" }) if (cls.EndsWith(suf)) cls = cls.Substring(0, cls.Length - suf.Length);
    cls = cls.TrimEnd('0','1','2','3','4','5','6','7','8','9');
    foreach (var ph in t.GetProperties())
    {
        string p = md.GetString(md.GetPropertyDefinition(ph).Name);
        if (p.EndsWith("Property")) p = p.Substring(0, p.Length - 8);
        var k = (cls, p);
        if (!propVer.TryGetValue(k, out var old) || v < old) propVer[k] = v;
    }
    foreach (var mh in t.GetMethods())
    {
        string m = md.GetString(md.GetMethodDefinition(mh).Name);
        if (m.StartsWith("Get") && !m.StartsWith("get_")) { var k = (cls, m.Substring(3)); if (!propVer.TryGetValue(k, out var old) || v < old) propVer[k] = v; }
    }
}
int PropV(string cls, string p)
{
    for (string c = cls; c != null; c = baseOf.GetValueOrDefault(c))
        if (propVer.TryGetValue((c, p), out var v)) return v;
    return -1;
}

XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
int hits = 0;
foreach (var f in Directory.EnumerateFiles(root, "*.xaml", SearchOption.AllDirectories))
{
    if (f.Contains("\\bin\\") || f.Contains("\\obj\\") || f.Contains("/bin/") || f.Contains("/obj/")) continue;
    XDocument doc;
    try { doc = XDocument.Load(f, LoadOptions.SetLineInfo); } catch { continue; }
    foreach (var e in doc.Descendants())
    {
        if (e.Name.Namespace != x) continue;
        string tag = e.Name.LocalName;
        int line = ((System.Xml.IXmlLineInfo)e).LineNumber;
        string owner = tag, member = null;
        if (tag.Contains('.')) { var parts = tag.Split('.'); owner = parts[0]; member = parts[1]; }
        if (member == null && classVer.TryGetValue(tag, out var cv) && cv > max) { Console.WriteLine($"{f}:{line}: element {tag} needs v{cv}"); hits++; }
        if (member != null) { int mv = PropV(owner, member); if (mv > max) { Console.WriteLine($"{f}:{line}: {tag} needs v{mv}"); hits++; } continue; }
        foreach (var a in e.Attributes())
        {
            if (a.IsNamespaceDeclaration || a.Name.Namespace != XNamespace.None) continue;
            string an = a.Name.LocalName; int av;
            if (an.Contains('.')) { var ps = an.Split('.'); av = PropV(ps[0], ps[1]); }
            else av = PropV(tag, an);
            if (av > max) { Console.WriteLine($"{f}:{line}: {tag}.{an} needs v{av}"); hits++; }
        }
        if (tag == "Setter")
        {
            string prop = (string)e.Attribute("Property");
            var style = e.Ancestors().FirstOrDefault(s => s.Name.LocalName == "Style" || s.Name.LocalName.EndsWith("Setters"));
            string target = (string)style?.Attribute("TargetType");
            if (prop != null && target != null)
            {
                target = target.Contains(':') ? target.Split(':')[1] : target;
                int sv = prop.Contains('.') ? PropV(prop.Split('.')[0], prop.Split('.')[1]) : PropV(target, prop);
                if (sv > max) { Console.WriteLine($"{f}:{line}: Setter {target}.{prop} needs v{sv}"); hits++; }
            }
        }
    }
}
Console.WriteLine($"-- {hits} issue(s); max allowed UniversalApiContract v{max}; known props {propVer.Count}");
