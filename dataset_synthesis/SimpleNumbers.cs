using HilbertAligned;
using HilbertText;
using System.Text.RegularExpressions;

// Select simple givens, never round the geometry or quietly delete an
// independent condition. Rejected candidates are resampled by FullProgram.
public static class SimpleNumbers
{
    public static bool Enabled;
    public static bool Short(string text)=>!Regex.IsMatch(text,@"\d+\.\d{3,}");
    static bool Numeric(Scene s,string attr)=>s.Clauses.Any(c=>Regex.IsMatch(c.Text,@"^Equal\("+Regex.Escape(attr)+@",-?\d+(?:\.\d{1,2})?\)$"));
    static bool Line(Scene s,char a,char b)=>Numeric(s,$"LengthOfLine({a}{b})")||Numeric(s,$"LengthOfLine({b}{a})");

    static bool Derived(Scene s,Measure m)
    {
        foreach(var solid in s.Solids)
        {
            if(solid.Type=="Cone")
            {
                string c=solid.Names[0],p=solid.Names[1];
                bool inputs=Numeric(s,$"RadiusOfCircle({c})")&&Numeric(s,$"HeightOfCone({c},{p})");
                if(inputs&&(m.Attribute==$"BusbarOfCone({c},{p})"||Regex.IsMatch(m.Attribute,@"^LengthOfLine\([A-Z]{2}\)$")&&m.Attribute.Contains(p)))
                {
                    // Only an apex-to-rim line is a cone generator.
                    if(m.Attribute.StartsWith("Busbar"))return true;
                    var edge=m.Attribute[13..^1];string other=edge.Replace(p,"");
                    if(other.Length==1&&(s.Circles.Any(q=>q.Name==c&&q.RimPoints.Contains(other))
                        ||s.Clauses.Any(q=>q.Section=="construction_cdl"&&q.Text.StartsWith($"Cocircular({c},")&&q.Text[($"Cocircular({c},").Length..^1].Contains(other))))return true;
                }
            }
            if(solid.Type=="Cuboid")
            {
                string v=solid.Names[0];
                (int,int)[][] axes=[[(0,1),(3,2),(4,5),(7,6)],[(0,3),(1,2),(4,7),(5,6)],[(0,4),(1,5),(2,6),(3,7)]];
                if(axes.All(group=>group.Any(e=>Line(s,v[e.Item1],v[e.Item2])))
                    &&(m.Attribute.StartsWith("MeasureOfAngle(")||m.Attribute.StartsWith("LengthOfLine(")&&m.Attribute[13..^1].All(v.Contains)))return true;
            }
        }
        if(m.Attribute.StartsWith("HeightOfTriangle("))
        {
            string triangle=m.Attribute[17..^1];
            return s.Clauses.Any(c=>c.Text.StartsWith("EquilateralTriangle(")&&c.Text[20..^1].Order().SequenceEqual(triangle.Order()))
                &&Enumerable.Range(0,3).Any(i=>Line(s,triangle[i],triangle[(i+1)%3]));
        }
        if(m.Attribute.StartsWith("LengthOfLine("))
        foreach(var c in s.Clauses.Where(c=>c.Text.StartsWith("RightTriangle(")))
        {
            string t=c.Text[14..^1],edge=m.Attribute[13..^1];
            var sides=Enumerable.Range(0,3).Select(i=>string.Concat(t[i],t[(i+1)%3])).ToArray();
            if(sides.Any(e=>e==edge||new string(e.Reverse().ToArray())==edge)
                &&sides.Where(e=>e!=edge&&new string(e.Reverse().ToArray())!=edge).All(e=>Line(s,e[0],e[1])))return true;
        }
        return false;
    }

    public static TextExample Apply(TextExample example)
    {
        var s=example.Scene;
        foreach(var m in s.Measures.ToArray())
        {
            if(m.DisplayValue is not null||Short(m.PrintedValue)||!Derived(s,m))continue;
            s.Measures.Remove(m);
            s.Clauses.RemoveAll(c=>c.Section=="image_cdl"&&c.Text.StartsWith($"Equal({m.Attribute},"));
            s.Repairs.Add("simple_numbers_derived_dimension_omitted:"+m.Attribute);
        }
        foreach(var m in s.Measures)
            if(!Short(m.PrintedValue))throw new InvalidDataException("Simple-number independent dimension requires resampling: "+m.Attribute);
        if(example.GivenProse.Append(example.Request).Concat(s.Texts.Select(t=>t.Text)).Any(t=>!Short(t)))
            throw new InvalidDataException("Simple-number prose requires resampling");
        // Prose and diagram targets both describe givens; no hidden long
        // numeric 'known facts' may survive after the corresponding label is removed.
        if(s.Clauses.Any(c=>!Short(c.Text)))throw new InvalidDataException("Simple-number target requires resampling");
        return example;
    }
}
