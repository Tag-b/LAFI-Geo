using System.Drawing;
using R=HilbertReviewedV11;

namespace HilbertFull;

public static partial class FocusedV13
{
    // A constant-depth extrusion of a concave hexagon. It decomposes into two
    // trapezoidal prisms at the waist, not two homothetic pyramid frustums.
    // M/N/O are visibly named perpendicular-height witnesses on the front face.
    static void HourglassPrism(B b,int k,Random rng,bool language)
    {
        var d=b.S.D;
        double bottom=rng.Next(100,151)/10.0,top=rng.Next(110,161)/10.0;
        double waist=rng.Next(35,61)/10.0,lower=rng.Next(55,86)/10.0,upper=rng.Next(55,96)/10.0;
        double depth=rng.Next(25,46)/10.0;
        double h=lower+upper;float scale=350/(float)h;
        float side=k==3?-1:1,cx=k==3?550:420,by=605;
        PointF Q(R.V p)=>new(cx+(float)(p.X+side*.7*p.Y)*scale,by-(float)(p.Z+.38*p.Y)*scale);
        R.V[] section=[new(-bottom/2,0,0),new(bottom/2,0,0),new(waist/2,0,lower),
            new(top/2,0,h),new(-top/2,0,h),new(-waist/2,0,lower)];
        const string front="ABCDEF",back="GHIJKL";
        for(int i=0;i<6;i++){
            b.P(front[i].ToString(),section[i],Q(section[i]));
            var p=section[i] with{Y=depth};b.P(back[i].ToString(),p,Q(p));
        }
        var faces=new List<string>{front,back};
        for(int i=0;i<6;i++)faces.Add($"{front[i]}{front[(i+1)%6]}{back[(i+1)%6]}{back[i]}");
        foreach(string face in faces)b.Face(face);
        b.C("Coplanar(U,ABCDEF)");b.C("Coplanar(V,GHIJKL)");b.Fact("Prism(U,V)");
        b.S.Geometry.Add(new("PolygonPrism",[front,back,"U","V"],[depth],
            (front+back).ToDictionary(c=>c.ToString(),c=>b.Points[c.ToString()])));
        b.Roles.Add(new{entity="Prism(U,V)",role="one concave hexagonal prism; two trapezoidal-prism portions joined at the waist; constant extrusion depth"});

        // Hidden boundaries first; visible lateral faces then opaque front.
        foreach(string face in faces){var points=face.Select(c=>b.Screen[c.ToString()]).ToArray();for(int i=0;i<points.Length;i++)d.Line(points[i],points[(i+1)%points.Length],true);}
        for(int i=0;i<6;i++){
            var a=section[i];var z=section[(i+1)%6];double dx=z.X-a.X,dz=z.Z-a.Z;
            if(dz*side*.7-dx*.38<=1e-8)continue;
            d.Polygon(faces[i+2].Select(c=>b.Screen[c.ToString()]).ToArray(),Color.FromArgb(i==3?247:233, i==3?249:240, i==3?252:245));
        }
        d.Polygon(front.Select(c=>b.Screen[c.ToString()]).ToArray(),Color.White);
        d.Line(b.Screen["F"],b.Screen["C"],true); // visible decomposition witness, not a new external face
        foreach(var (name,z) in new[]{("M",0.0),("N",lower),("O",h)}){
            var p=new R.V(0,0,z);b.P(name,p,Q(p));
        }
        d.Line(b.Screen["M"],b.Screen["O"],true);
        b.Face("MO");b.C("Collinear(MNO)");b.C("Collinear(AMB)");b.C("Collinear(FNC)");b.C("Collinear(EOD)");
        foreach(var (centre,right) in new[]{("M","B"),("N","C"),("O","D")}){
            d.Right(b.Screen[centre],b.Screen[right],b.Screen[centre=="O"?"M":"O"]);
            b.Fact($"PerpendicularBetweenLine(MO,{(centre=="M"?"AB":centre=="N"?"FC":"ED")})");
            b.VisibleName(centre,-23,centre=="O"?29:-23);
        }
        if(k==1){
            // Do not label back vertices that the opaque front face hides.
            foreach(var (name,dx,dy) in new[]{("A",-22f,24f),("B",22f,24f),("C",22f,20f),
                ("D",24f,25f),("E",-24f,25f),("F",-24f,25f),
                ("H",22f,24f),("I",25f,3f),("J",22f,-32f),("K",-20f,-32f)})b.VisibleName(name,dx,dy);
        }

        // External witness dimensions bind to true perpendicular spans. Heights
        // are never attached to either sloping edge of the hourglass outline.
        void Dimension(string attr,R.V a,R.V z,PointF da,PointF dz,PointF at,double value,string role,string? symbol=null){
            PointF qa=Q(a),qz=Q(z);d.SpanArrow(da,dz);
            d.Line(qa,da);d.Line(qz,dz);
            if(symbol is null)b.NumericUnit(attr,value,"cm",role,at);else b.SymbolUnit(attr,symbol,value,"cm",role,at);
            b.RelationEvidence.Add(new{kind="hourglass_dimension",attribute=attr,world_from=a,world_to=z,
                screen_from=qa,screen_to=qz,dimension_from=da,dimension_to=dz,label_at=at,value,role});
        }
        float left=section.Min(p=>Q(p).X)-85;
        Dimension("LengthOfLine(MN)",b.Points["M"],b.Points["N"],new(left,Q(b.Points["M"]).Y),new(left,Q(b.Points["N"]).Y),
            new(left-50,(b.Screen["M"].Y+b.Screen["N"].Y)/2),lower,"lower perpendicular height",k==2?"h":null);
        Dimension("LengthOfLine(NO)",b.Points["N"],b.Points["O"],new(left,Q(b.Points["N"]).Y),new(left,Q(b.Points["O"]).Y),
            new(left-50,(b.Screen["N"].Y+b.Screen["O"].Y)/2),upper,"upper perpendicular height",k==2?"g":null);
        float topY=b.Screen["E"].Y-100;
        Dimension("LengthOfLine(ED)",b.Points["E"],b.Points["D"],new(b.Screen["E"].X,topY),new(b.Screen["D"].X,topY),
            new(cx,topY-25),top,"upper front width");
        var wa=b.Screen["F"];var wz=b.Screen["C"];
        Dimension("LengthOfLine(FC)",b.Points["F"],b.Points["C"],Add(wa,0,55),Add(wz,0,55),
            new(cx+48,wa.Y+82),waist,"waist width");
        // The extrusion witness uses the top edge on the receding side.
        string start=side>0?"D":"E",end=side>0?"J":"K";
        var a0=b.Screen[start];var a1=b.Screen[end];float ox=side*62,oy=-12;
        Dimension($"LengthOfLine({start}{end})",b.Points[start],b.Points[end],Add(a0,ox,oy),Add(a1,ox,oy),
            new((a0.X+a1.X)/2+side*113,(a0.Y+a1.Y)/2-12),depth,"constant extrusion depth");
        if(k==3)Dimension("LengthOfLine(AB)",b.Points["A"],b.Points["B"],Add(b.Screen["A"],0,48),Add(b.Screen["B"],0,48),
            new(cx,680),bottom,"lower front width");
        b.RelationEvidence.Add(new{kind="hourglass_prism",front,back,faces,waist_segment="FC",height_witness="MNO",
            bottom_width=bottom,top_width=top,waist_width=waist,lower_height=lower,upper_height=upper,depth,
            projection=new{cx,by,scale,depth_x=side*.7,depth_y=.38},decomposition="two trapezoidal prisms; waist rectangle is internal, not an extra external face"});
        if(language)b.Prose.Add("The solid is a prism with a constant depth and an indented front profile.");
    }
}
