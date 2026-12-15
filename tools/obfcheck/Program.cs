// v7.83 — confere o VYRON.dll ofuscado.
//  1) Nomes de tipo: o .NET guarda o nome da classe interna dos métodos async como TEXTO (atributo AsyncStateMachine) e
//     o lê de volta ao montar a pilha de um erro. Nome com espaço/símbolo Unicode quebra isso (ex.ToString() falha).
//  2) Tipos anônimos (new { a, b }): o System.Text.Json precisa dos nomes dos parâmetros do construtor; o Obfuscar
//     apagava esses nomes ("contains parameters with null names").
using System.Globalization;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

if (args.Length != 1 || !File.Exists(args[0])) { Console.Error.WriteLine("uso: obfcheck <VYRON.dll>"); return 2; }
using var fs = File.OpenRead(args[0]);
using var pe = new PEReader(fs);
var md = pe.GetMetadataReader();
int errors = 0, anon = 0, types = 0;

static bool BadChar(char c) =>
    char.IsWhiteSpace(c) || char.IsControl(c) || ",[]&*+\\\"'".Contains(c) ||   // '=' fica: o compilador usa em __StaticArrayInitTypeSize=N
    CharUnicodeInfo.GetUnicodeCategory(c) is UnicodeCategory.Format or UnicodeCategory.SpaceSeparator or UnicodeCategory.LineSeparator
        or UnicodeCategory.ParagraphSeparator or UnicodeCategory.PrivateUse or UnicodeCategory.Surrogate or UnicodeCategory.OtherNotAssigned;

bool IsCompilerGenerated(TypeDefinition t)
{
    foreach (var h in t.GetCustomAttributes())
    {
        var ca = md.GetCustomAttribute(h);
        if (ca.Constructor.Kind != HandleKind.MemberReference) continue;
        var mr = md.GetMemberReference((MemberReferenceHandle)ca.Constructor);
        if (mr.Parent.Kind != HandleKind.TypeReference) continue;
        var tr = md.GetTypeReference((TypeReferenceHandle)mr.Parent);
        if (md.GetString(tr.Name) == "CompilerGeneratedAttribute") return true;
    }
    return false;
}

foreach (var th in md.TypeDefinitions)
{
    var t = md.GetTypeDefinition(th);
    var name = md.GetString(t.Name); var ns = md.GetString(t.Namespace);
    if (name == "<Module>") continue;
    types++;
    var full = (ns.Length > 0 ? ns + "." : "") + name;
    if (full.Any(BadChar)) { if (errors++ < 20) Console.WriteLine($"::error::nome de tipo que o .NET não lê de volta: \"{full}\" ({string.Join(" ", full.Where(BadChar).Select(c => "U+" + ((int)c).ToString("X4")).Distinct())})"); }

    // tipo anônimo: gerado pelo compilador, de primeiro nível, genérico, com construtor de N parâmetros (N = genéricos)
    var gp = t.GetGenericParameters().Count;
    if (gp == 0 || !t.GetDeclaringType().IsNil || !IsCompilerGenerated(t)) continue;
    foreach (var mh in t.GetMethods())
    {
        var m = md.GetMethodDefinition(mh);
        if (md.GetString(m.Name) != ".ctor") continue;
        var ps = m.GetParameters().Select(p => md.GetParameter(p)).Where(p => p.SequenceNumber > 0).ToList();
        var sig = m.DecodeSignature(new Nothing(), null);
        if (sig.ParameterTypes.Length != gp) continue;
        anon++;
        var named = ps.Count(p => !p.Name.IsNil && md.GetString(p.Name).Length > 0);
        if (named != gp && errors++ < 40) Console.WriteLine($"::error::tipo anônimo \"{full}\" sem os nomes dos parâmetros do construtor ({named}/{gp}) — o System.Text.Json não consegue gerar o JSON");
    }
}
Console.WriteLine($"obfcheck: {types} tipos, {anon} tipos anônimos conferidos, {errors} problema(s)");
if (anon == 0) { Console.WriteLine("::error::nenhum tipo anônimo encontrado — a conferência não funcionou"); return 1; }
return errors == 0 ? 0 : 1;

sealed class Nothing : ISignatureTypeProvider<int, object?>
{
    public int GetArrayType(int e, ArrayShape s) => 0; public int GetByReferenceType(int e) => 0; public int GetFunctionPointerType(MethodSignature<int> s) => 0;
    public int GetGenericInstantiation(int g, System.Collections.Immutable.ImmutableArray<int> a) => 0; public int GetGenericMethodParameter(object? c, int i) => 0;
    public int GetGenericTypeParameter(object? c, int i) => 0; public int GetModifiedType(int m, int u, bool r) => 0; public int GetPinnedType(int e) => 0;
    public int GetPointerType(int e) => 0; public int GetPrimitiveType(PrimitiveTypeCode t) => 0; public int GetSZArrayType(int e) => 0;
    public int GetTypeFromDefinition(MetadataReader r, TypeDefinitionHandle h, byte k) => 0; public int GetTypeFromReference(MetadataReader r, TypeReferenceHandle h, byte k) => 0;
    public int GetTypeFromSpecification(MetadataReader r, object? c, TypeSpecificationHandle h, byte k) => 0;
}
