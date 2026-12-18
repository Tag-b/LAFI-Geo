using System.Drawing;
using R=HilbertReviewedV11;

namespace HilbertFull;

public static partial class FocusedV13
{
    public const string ObliqueCylinderFamily="oblique_chord_cylinder";
    public const int ObliqueCylinderVariantCount=8;
    public static string ObliqueCylinderVariantName(int k)=>
        $"{(k<4?"vertical":"horizontal")}_{((k&2)==0?"forward":"reverse")}_{((k&1)==0?"unlabelled":"named")}";
    public static int AnnotationVariantCount(string family)=>IsHalfCylinderFamily(family)?HalfCylinderVariantCount:
        family==SparseSphereCylinderFamily?SparseSphereCylinderVariantCount:
        family==ObliqueCylinderFamily?ObliqueCylinderVariantCount:
        family==ThreeCylinderDimensionFamily?ThreeCylinderDimensionVariantCount:
        family==NamedBoxFamily?NamedBoxVariantCount:4;
    public static int? BalancedAnnotationVariant(string family,int accepted)=>
        IsHalfCylinderFamily(family)||family==SparseSphereCylinderFamily||family==ObliqueCylinderFamily||family==ThreeCylinderDimensionFamily||family==NamedBoxFamily||family==CuboidInvertedPyramidFamily?
            accepted%AnnotationVariantCount(family):null;

    static void ObliqueCylinderVariant(B b,int k,Random rng,bool language)
    {
        if(k is <0 or >=ObliqueCylinderVariantCount)throw new ArgumentOutOfRangeException(nameof(k));
        bool horizontal=k>=4,named=(k&1)!=0;float mirror=(k&2)==0?1:-1;
        double r=rng.Next(150,601)/100.0,h=r*rng.Next(36,51)/10.0;
        double length=Math.Sqrt(h*h+4*r*r);
        float axisPixels=horizontal?rng.Next(460,501):rng.Next(360,401);
        float scale=axisPixels/(float)h,rx=(float)r*scale,ratio=rng.Next(18,29)/100f;
        const float cx=480,bottom=600,left=180,cy=405;
        PointF Project(R.V p)=>horizontal?
            new(left+(float)(p.Z+ratio*p.Y)*scale,cy+mirror*(float)p.X*scale):
            new(cx+mirror*(float)p.X*scale,bottom-(float)(p.Z-ratio*p.Y)*scale);
        foreach(var (n,p) in new[]{("O",new R.V(0,0,0)),("P",new R.V(0,0,h)),
            ("A",new R.V(-r,0,h)),("C",new R.V(r,0,0))})b.P(n,p,Project(p));
        b.Cylinder("O","P",r,h,"one cylinder with an internal oblique rim-to-rim segment");
        b.C("Cocircular(P,A)");b.C("Cocircular(O,C)");b.Face("AC");
        var d=b.S.D;var o=b.Screen["O"];var pTop=b.Screen["P"];
        var a=b.Screen["A"];var c=b.Screen["C"];
        if(horizontal){
            foreach(float y in new[]{cy-rx,cy+rx})d.Line(new(o.X,y),new(pTop.X,y));
            d.Ellipse(o.X,cy,rx*ratio,rx);
            d.Arc(pTop.X,cy,rx*ratio,rx,-90,180);d.Arc(pTop.X,cy,rx*ratio,rx,90,180,true);
        }else{
            foreach(float x in new[]{cx-rx,cx+rx})d.Line(new(x,o.Y),new(x,pTop.Y));
            d.Arc(cx,o.Y,rx,rx*ratio,0,180);d.Arc(cx,o.Y,rx,rx*ratio,180,180,true);
            d.Ellipse(cx,pTop.Y,rx,rx*ratio);
        }
        d.Line(a,c);d.Ellipse(pTop.X,pTop.Y,3,3,fill:Color.Black);
        if(named){
            if(horizontal){b.VisibleName("A",20,-mirror*22);b.VisibleName("C",-20,mirror*22);}
            else{b.VisibleName("A",-mirror*22,-17);b.VisibleName("C",mirror*22,20);}
        }
        // L follows its segment midpoint and normal, with a small clear gap.
        // It must be distinctly closer to AC than to either axial side edge.
        float dx=c.X-a.X,dy=c.Y-a.Y,norm=MathF.Sqrt(dx*dx+dy*dy);
        PointF label=new((a.X+c.X)/2-dy/norm*24,(a.Y+c.Y)/2+dx/norm*24);
        b.Symbol("LengthOfLine(AC)","l",length,"internal oblique segment AC, not the cylinder axis",label,"L");
        b.RelationEvidence.Add(new{kind="oblique_segment_label",attribute="LengthOfLine(AC)",symbol="l",printed="L",
            world_from=b.Points["A"],world_to=b.Points["C"],screen_from=a,screen_to=c,label_at=label,value=length,normal_offset=24});

        // Radius dimension endpoints are centre P and the opposite rim point.
        // The bracket/arrow is outside the face, independently of the L label.
        R.V rim=new(r,0,h);PointF radialEnd=Project(rim),da,dz,radialLabel;
        if(horizontal){
            float x=pTop.X+rx*ratio+38;da=new(x,pTop.Y);dz=new(x,radialEnd.Y);
            radialLabel=new(x+62,(da.Y+dz.Y)/2);
        }else{
            float y=pTop.Y-rx*ratio-42;da=new(pTop.X,y);dz=new(radialEnd.X,y);
            radialLabel=new((da.X+dz.X)/2,y-25);
        }
        d.Line(pTop,da);d.Line(radialEnd,dz);d.SpanArrow(da,dz);
        // A prose slot moves only this visible radius into text_cdl. L stays
        // tied to the drawn segment in image_cdl in both input modes.
        b.Promote=language;
        b.NumericUnit("RadiusOfCircle(P)",r,"cm","radius of the P end face",radialLabel);
        b.Span("RadiusOfCircle(P)",b.Points["P"],rim,b.Points["P"],r,"radius",r);
        b.RelationEvidence.Add(new{kind="oblique_radius_dimension",attribute="RadiusOfCircle(P)",
            world_from=b.Points["P"],world_to=rim,screen_from=pTop,screen_to=radialEnd,
            dimension_from=da,dimension_to=dz,label_at=radialLabel,value=r,source=language?"prose":"diagram"});
        b.RelationEvidence.Add(new{kind="oblique_cylinder_variant",variant=k,layout=ObliqueCylinderVariantName(k),
            horizontal,mirror_x=mirror,named_endpoints=named,radius=r,height=h,diagonal_length=length,
            projection=new{cx,bottom,left,cy,scale,end_ratio=ratio},
            side_edges=horizontal?new[]{new[]{new PointF(o.X,cy-rx),new PointF(pTop.X,cy-rx)},new[]{new PointF(o.X,cy+rx),new PointF(pTop.X,cy+rx)}}:
                new[]{new[]{new PointF(cx-rx,o.Y),new PointF(cx-rx,pTop.Y)},new[]{new PointF(cx+rx,o.Y),new PointF(cx+rx,pTop.Y)}}});
    }
}
