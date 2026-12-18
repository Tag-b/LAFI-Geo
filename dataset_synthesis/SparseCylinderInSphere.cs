using System.Drawing;
using R=HilbertReviewedV11;

namespace HilbertFull;

public static partial class FocusedV13
{
    public const string SparseSphereCylinderFamily="sparse_cylinder_in_sphere";
    public const int SparseSphereCylinderVariantCount=8;
    public static string SparseSphereCylinderVariantName(int k)=>
        $"{((k&4)==0?"right":"left")}_sphere_{((k&1)==0?"r":"numeric")}_height_{((k&2)==0?"numeric":"h")}";

    // Only two printed givens. The hidden physical radius of the cylinder is
    // needed to draw it correctly, but must never become an invented CDL given.
    static void SparseCylinderInSphere(B b,int k,Random rng,bool language)
    {
        if(k is <0 or >=SparseSphereCylinderVariantCount||language)
            throw new InvalidDataException("Sparse sphere-cylinder variant or language mismatch");
        var d=b.S.D;
        double u=rng.Next(70,401)/100.0,R=5*u;
        bool tall=rng.Next(2)==0,numericRadius=(k&1)!=0,symbolHeight=(k&2)!=0;
        double h=(tall?8:6)*u,a=(tall?3:4)*u;
        double elevation=rng.Next(12,23)*Math.PI/180,sin=Math.Sin(elevation),cos=Math.Cos(elevation);
        float cx=470,cy=390,size=rng.Next(218,242),scale=size/(float)R,mirror=(k&4)==0?1:-1;
        PointF Project(R.V p)=>new(cx+mirror*(float)p.X*scale,cy-(float)(p.Z*cos+p.Y*sin)*scale);
        R.V o=new(0,0,0),p=new(0,0,-h/2),q=new(0,0,h/2);
        b.P("O",o,Project(o));b.P("P",p,Project(p));b.P("Q",q,Project(q));
        b.C("Cospherical(O)");b.Solid("Sphere",["O"],[R],"enclosing sphere; O is its centre");
        b.Cylinder("P","Q",a,h,"one inscribed cylinder; lower P and upper Q are distinct from sphere centre O");
        b.C("Collinear(POQ)");

        // An orthographic projection preserves the sphere silhouette as a
        // circle. Every point of either cylinder rim lies on that sphere.
        d.Ellipse(cx,cy,size,size,fill:Color.FromArgb(245,247,253));
        float rx=(float)a*scale,ry=rx*(float)sin,lo=Project(p).Y,hi=Project(q).Y;
        foreach(float x in new[]{cx-rx,cx+rx})d.Line(new(x,lo),new(x,hi));
        d.Arc(cx,lo,rx,ry,180,180,true);d.Arc(cx,lo,rx,ry,0,180);
        d.Arc(cx,hi,rx,ry,180,180,true);d.Arc(cx,hi,rx,ry,0,180);
        d.Line(Project(p),Project(q),true);
        foreach(var centre in new[]{p,o,q}){var s=Project(centre);d.Ellipse(s.X,s.Y,2.8f,2.8f,fill:Color.Black);}

        // Choose a top-rim point that also lies on the apparent sphere contour:
        // it has zero component along the viewing direction (0,cos,-sin).
        double rimY=h/2*Math.Tan(elevation),rimX=Math.Sqrt(a*a-rimY*rimY);
        R.V rim=new(rimX,rimY,h/2);PointF start=Project(o),end=Project(rim);
        d.Line(start,end,true);d.Ellipse(end.X,end.Y,2.8f,2.8f,fill:Color.Black);
        float dx=end.X-start.X,dy=end.Y-start.Y,len=MathF.Sqrt(dx*dx+dy*dy);
        PointF radialLabel=new((start.X+end.X)/2-mirror*dy/len*35,(start.Y+end.Y)/2+mirror*dx/len*35);
        const string radial="RadiusOfSphere(O)",height="HeightOfCylinder(P,Q)";
        if(numericRadius)b.NumericUnit(radial,R,"cm","sphere radius, not the cylinder base radius",radialLabel);
        else b.Symbol(radial,"r",R,"sphere centre to sphere rim",radialLabel);
        b.Span(radial,o,rim,o,R,"radius",R);
        b.RelationEvidence.Add(new{kind="sphere_cylinder_radius_ray",attribute=radial,
            world_from=o,world_to=rim,screen_from=start,screen_to=end,label_at=radialLabel,value=R});

        // External end-plane witnesses give the cylinder's axial height, never
        // the sphere diameter or the slanted radius. Put them opposite the ray.
        float dimX=cx-mirror*(size+35);
        R.V lowerWitness=new(-a,0,-h/2),upperWitness=new(-a,0,h/2);
        PointF da=new(dimX,lo),dz=new(dimX,hi),heightLabel=new(dimX-mirror*65,(lo+hi)/2);
        d.Line(Project(lowerWitness),da);d.Line(Project(upperWitness),dz);d.SpanArrow(da,dz);
        if(symbolHeight)b.Symbol(height,"h",h,"cylinder axis height",heightLabel);
        else b.NumericUnit(height,h,"cm","cylinder axis height",heightLabel,"h = ");
        b.RelationEvidence.Add(new{kind="sphere_cylinder_height_dimension",attribute=height,
            world_from=lowerWitness,world_to=upperWitness,screen_from=Project(lowerWitness),screen_to=Project(upperWitness),
            dimension_from=da,dimension_to=dz,label_at=heightLabel,value=h});
        b.RelationEvidence.Add(new{kind="sparse_sphere_cylinder",variant=k,layout=SparseSphereCylinderVariantName(k),
            numeric_sphere_radius=numericRadius,symbol_height=symbolHeight,sphere_radius=R,cylinder_radius=a,height=h,
            virtual_names=new{sphere="O",lower="P",upper="Q"},
            projection=new{cx,cy,scale,mirror_x=mirror,elevation},
            cylinder_rims=new[]{-h/2,h/2}.Select(z=>Enumerable.Range(0,96).Select(i=>{
                double angle=2*Math.PI*i/96;return new R.V(a*Math.Cos(angle),a*Math.Sin(angle),z);
            }).ToArray()).ToArray()});
    }
}
