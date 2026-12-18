namespace HilbertFull;

public static partial class FocusedV13
{
    public const string NamedBoxFamily="named_box_diagonal";
    public const int NamedBoxVariantCount=8;
    public static string NamedBoxVertices(int k)=>new[]{"HGFEDCBA","EFGHABCD","ABCDEFGH","QRTSVWXY"}[k%4];
    public static string NamedBoxVariantName(int k)=>$"{(k<4?"cuboid":"cube")}_{NamedBoxVertices(k)}";
}
