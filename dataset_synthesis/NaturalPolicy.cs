using HilbertAligned;

public static class NaturalPolicy
{
    public static bool Unlabeled,Horizontal;
    public static readonly HashSet<string> Eligible=["cylinder","cone","sphere","cube","cuboid","hemisphere","half_cone","two_cylinders","three_cylinders","cone_cylinder","cone_hemisphere","cylinder_sphere","altitude_prism"];
    public const string Naming="Visible names are preserved with documented subscript/prime normalization. Unlabeled metric diagrams use fixed, geometry-based entity conventions; random hidden identifiers are forbidden. Unlabeled cuboids use negative yaw so A is the leftmost bottom corner, B its lower projected neighbour, C the opposite corner, D the other neighbour; EFGH are vertically above ABCD. These are project conventions, not a claim that Hilbert always names the same way.";
    public const string Instruction=" For unlabeled single metric diagrams, use Cone(O,P), Cylinder(O,P) or Sphere(O), with O the base/sphere centre and P the top centre or apex. A cube/cuboid uses ABCD on the bottom and EFGH directly above, U/V for bottom/top planes; A is the leftmost bottom corner, B the lower of its two adjacent bottom corners, followed by C and D around the base. Two or three connected cylinders use A/B, C/D, E/F from bottom to top, or left to right when horizontal, keeping distinct names at shared centres. A cylinder followed by a cone uses Cylinder(A,B), Cone(B,P), with the cone above or to the right. A cone with a hemisphere below uses Cone(O,P), Hemisphere(O), without Sphere(O). A cylinder followed by a sphere above or to the right uses Cylinder(A,B), Sphere(O). Preserve whether a shown sphere quantity is a radius or diameter. A hemisphere is declared only by the standalone project-extension Hemisphere(O); RadiusOfSphere and DiameterOfSphere still describe its radial quantities; a half cone retains the supporting Cone convention. These fixed entity names are supplied by this instruction, not read as printed letters.";
    public static double Number(Random rng,int min,int max)
    {
        if(!SimpleNumbers.Enabled)return rng.Next(5)<4?rng.Next(min*4,max*4+1)/4.0:rng.Next(min*100,max*100+1)/100.0;
        int unit=rng.Next(10) switch{<5=>1,<8=>10,_=>100};
        return rng.Next(min*unit,max*unit+1)/(double)unit;
    }
    public static Dictionary<string,string> CanonicalNames(Scene scene)=>scene.Points.Select(p=>p.Name).Concat(scene.Planes.Select(p=>p.Name)).Concat(scene.Circles.Select(p=>p.Name)).Distinct().ToDictionary(n=>n,n=>n);
    public static IEnumerable<NamedPoint[]> PointGroups(Scene scene)=>scene.Points.GroupBy(p=>(Math.Round(p.Position.X,7),Math.Round(p.Position.Y,7),Math.Round(p.Position.Z,7))).Select(g=>g.ToArray());
    public static bool[] Schedule(Family[] families,bool[] language,int total,int seed)
    {
        var rng=new Random(seed);var result=new bool[total];
        foreach(var group in Enumerable.Range(0,total).Where(i=>!language[i]&&Eligible.Contains(families[i%families.Length].Id)).GroupBy(i=>families[i%families.Length].Id))
        {
            int count=(int)Math.Round(group.Count()*.8,MidpointRounding.AwayFromZero);
            foreach(int i in group.OrderBy(_=>rng.Next()).Take(count))result[i]=true;
        }
        return result;
    }
}
