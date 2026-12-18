using System.Drawing;
using R=HilbertReviewedV11;

namespace HilbertFull;

public static partial class FocusedV13
{
    public const string ThreeCylinderDimensionFamily="three_cylinders_radial_dimension";
    public const int ThreeCylinderDimensionVariantCount=8;
    public static string ThreeCylinderDimensionVariantName(int k)=>
        $"{(k<4?"vertical":"horizontal")}_{((k&2)==0?"radius":"diameter")}_{((k&1)==0?"arrows":"ticks")}";

    static void ThreeCylinderDimensionVariant(B b,int k,Random rng,bool language)
    {
        if(k is <0 or >=ThreeCylinderDimensionVariantCount)throw new ArgumentOutOfRangeException(nameof(k));
        bool horizontal=k>=4,diameter=(k&2)!=0;
        // A single projection per view preserves proportions across all three
        // parts. Upright: wide thin caps. Side-on: tall narrow end ellipses.
        double outerRadius=rng.Next(35,56)/10.0;
        double middleRadius=Math.Round(outerRadius*rng.Next(28,40)/100,2);
        double outerHeight=Math.Round(outerRadius*(horizontal?rng.Next(135,161):rng.Next(28,39))/100,2);
        double middleHeight=Math.Round(horizontal?outerHeight*rng.Next(78,93)/100:outerRadius*rng.Next(155,181)/100,2);
        double[] radii=[outerRadius,middleRadius,outerRadius];
        double[] heights=[outerHeight,middleHeight,outerHeight];
        double total=heights.Sum();
        const float cx=425,baseY=600,left=170,cy=360;
        float axisPixels=horizontal?575:rng.Next(390,416);
        float scale=axisPixels/(float)total;
        float outerPixels=horizontal?rng.Next(122,139):rng.Next(190,211);
        float radiusScale=outerPixels/(float)outerRadius;
        float faceRatio=horizontal?rng.Next(24,29)/100f:rng.Next(9,12)/100f;
        string[] names=["A","B","C","D","E","F"];
        double[] starts=[0,heights[0],heights[0]+heights[1]];
        PointF Project(R.V p)=>horizontal?
            new(left+(float)p.X*scale+(float)p.Y*radiusScale*faceRatio,cy+(float)p.Z*radiusScale):
            new(cx+(float)p.X*radiusScale,baseY-(float)p.Z*scale+(float)p.Y*radiusScale*faceRatio);
        for(int i=0;i<3;i++){
            string a=names[2*i],z=names[2*i+1];
            R.V from=horizontal?new(starts[i],0,0):new(0,0,starts[i]);
            R.V to=horizontal?new(starts[i]+heights[i],0,0):new(0,0,starts[i]+heights[i]);
            b.P(a,from,Project(from));b.P(z,to,Project(to));
            b.Cylinder(a,z,radii[i],heights[i],"one of three aligned cylinders");
        }
        var d=b.S.D;
        b.Promote=false;

        // Paint the most distant solid first. Each filled capsule includes its
        // curved silhouette; only the visible end rim is added. Nearer parts
        // mask contact rims and rear edges, rather than drawing floating rings.
        PointF[] ArcPoints(PointF c,float rx,float ry,float start,float sweep)=>
            Enumerable.Range(0,91).Select(j=>{double t=(start+sweep*j/90)*Math.PI/180;return new PointF(c.X+rx*(float)Math.Cos(t),c.Y+ry*(float)Math.Sin(t));}).ToArray();
        foreach(int i in horizontal?new[]{2,1,0}:new[]{0,1,2}){
            var from=b.Screen[names[2*i]];var to=b.Screen[names[2*i+1]];
            float r=(float)radii[i]*radiusScale,minor=r*faceRatio;
            PointF[] hull=horizontal?
                ArcPoints(from,minor,r,90,180).Concat(ArcPoints(to,minor,r,270,180)).ToArray():
                ArcPoints(to,r,minor,180,180).Concat(ArcPoints(from,r,minor,0,180)).ToArray();
            d.Polygon(hull,Color.White);
            if(horizontal)d.Arc(from.X,from.Y,minor,r,-90,180);
            else d.Arc(to.X,to.Y,r,minor,0,180);
            b.RelationEvidence.Add(new{kind="three_cylinder_surface",cylinder_index=i,screen_start=from,screen_end=to,
                radius_pixels=r,face_rx=horizontal?minor:r,face_ry=horizontal?r:minor,opaque=true,hidden_edges_drawn=false});
        }

        void Dimension(PointF a,PointF z){
            if((k&1)==0)d.SpanArrow(a,z);
            else{
                d.Line(a,z,thickness:1.2f);float dx=z.X-a.X,dy=z.Y-a.Y,len=MathF.Sqrt(dx*dx+dy*dy);
                foreach(var p in new[]{a,z})d.Line(new(p.X-dy/len*5,p.Y+dx/len*5),new(p.X+dy/len*5,p.Y-dx/len*5),thickness:1.2f);
            }
        }
        void Extension(PointF a,PointF z)=>d.Line(a,z,thickness:1.0f);
        void Height(int i,PointF a,PointF z,PointF at){
            Dimension(a,z);string attr=$"HeightOfCylinder({names[2*i]},{names[2*i+1]})";
            string role=$"{(horizontal?(i==0?"left":i==1?"middle":"right"):(i==0?"lower":i==1?"middle":"upper"))} cylinder axial length";
            if(horizontal)b.Numeric(attr,heights[i],role,at);else b.NumericUnit(attr,heights[i],"cm",role,at);
            b.RelationEvidence.Add(new{kind="three_cylinder_height_dimension",cylinder_index=i,attribute=attr,
                world_from=b.Points[names[2*i]],world_to=b.Points[names[2*i+1]],screen_from=a,screen_to=z,label_at=at,value=heights[i]});
        }

        for(int i=0;i<3;i++){
            string a=names[2*i];float r=(float)(radii[i]*radiusScale),minor=r*faceRatio;
            var start=b.Screen[a];var end=b.Screen[names[2*i+1]];
            // Use the exposed outer ends A/F; C denotes the middle cylinder's
            // constant base radius, measured at its clearly visible mid-section.
            string circle=i==2?"F":a;
            R.V centre=i==1?(horizontal?new(starts[i]+heights[i]*.62,0,0):new(0,0,starts[i]+heights[i]/2)):b.Points[circle];
            R.V rim=horizontal?new(centre.X,centre.Y,centre.Z+radii[i]):new(centre.X+radii[i],centre.Y,centre.Z);
            R.V spanFrom=diameter?(horizontal?new(centre.X,centre.Y,centre.Z-radii[i]):new(centre.X-radii[i],centre.Y,centre.Z)):centre;
            PointF faceCentre=Project(centre),witnessFrom=Project(spanFrom),witnessTo=Project(rim);
            PointF dimensionFrom=witnessFrom,dimensionTo=witnessTo,label;
            if(horizontal){
                // Keep all axial dimensions outside the full silhouette. A
                // dimension below the narrow stem would cut through the two
                // wide end cylinders in this oblique view.
                float y=cy+outerPixels+54;
                Extension(new(start.X,cy+outerPixels+6),new(start.X,y+7));Extension(new(end.X,cy+outerPixels+6),new(end.X,y+7));
                Height(i,new(start.X,y),new(end.X,y),new((start.X+end.X)/2,y+28));
                if(i==1)label=new(faceCentre.X-37,(dimensionFrom.Y+dimensionTo.Y)/2);
                else{
                    float x=i==0?100:end.X+minor+48;
                    dimensionFrom=new(x,witnessFrom.Y);dimensionTo=new(x,witnessTo.Y);
                    label=new(i==0?50:x+51,(dimensionFrom.Y+dimensionTo.Y)/2);
                }
            }else{
                float x=cx+outerPixels+62;
                Extension(new(cx+outerPixels+6,start.Y),new(x+7,start.Y));Extension(new(cx+outerPixels+6,end.Y),new(x+7,end.Y));
                Height(i,new(x,end.Y),new(x,start.Y),new(x+54,(start.Y+end.Y)/2));
                if(i==0){float y=baseY+minor+38;dimensionFrom=new(witnessFrom.X,y);dimensionTo=new(witnessTo.X,y);label=new((dimensionFrom.X+dimensionTo.X)/2,y+27);}
                else if(i==1)label=new((dimensionFrom.X+dimensionTo.X)/2,faceCentre.Y-30);
                else label=new((dimensionFrom.X+dimensionTo.X)/2,faceCentre.Y-minor-27);
            }
            bool prose=language&&i==0;
            if(!prose){
                if(!horizontal&&i==0){
                    Extension(new(witnessFrom.X,baseY+minor+6),new(dimensionFrom.X,dimensionFrom.Y+6));
                    Extension(new(witnessTo.X,baseY+minor+6),new(dimensionTo.X,dimensionTo.Y+6));
                }else{
                    if(dimensionFrom!=witnessFrom)Extension(witnessFrom,dimensionFrom);
                    if(dimensionTo!=witnessTo)Extension(witnessTo,dimensionTo);
                }
                Dimension(dimensionFrom,dimensionTo);
                if(!diameter)d.Ellipse(dimensionFrom.X,dimensionFrom.Y,2.8f,2.8f,fill:Color.Black);
            }
            string attr=$"{(diameter?"Diameter":"Radius")}OfCircle({circle})";
            double value=diameter?2*radii[i]:radii[i];
            b.Promote=prose;
            string radialRole=$"{(horizontal?(i==0?"left":i==1?"middle":"right"):(i==0?"lower":i==1?"middle":"upper"))} cylinder base {(diameter?"diameter":"radius")}";
            if(horizontal)b.Numeric(attr,value,radialRole,label);else b.NumericUnit(attr,value,"cm",radialRole,label);
            b.Span(attr,spanFrom,rim,centre,radii[i],diameter?"diameter":"radius",value);
            b.RelationEvidence.Add(new{kind="three_cylinder_circle_dimension",cylinder_index=i,attribute=attr,dimension_kind=diameter?"diameter":"radius",
                world_centre=centre,world_from=spanFrom,world_to=rim,witness_from=witnessFrom,witness_to=witnessTo,
                screen_from=dimensionFrom,screen_to=dimensionTo,label_at=label,value,source=prose?"prose":"diagram"});
        }
        b.RelationEvidence.Add(new{kind="three_cylinder_dimension_variant",variant=k,layout=ThreeCylinderDimensionVariantName(k),horizontal,diameter,
            projection=new{cx,base_y=baseY,left,cy,axis_scale=scale,radius_scale=radiusScale,face_ratio=faceRatio},
            draw_order=horizontal?new[]{2,1,0}:new[]{0,1,2},opaque_surface_occlusion=true,all_three_cylinders_marked=!language});
    }
}
