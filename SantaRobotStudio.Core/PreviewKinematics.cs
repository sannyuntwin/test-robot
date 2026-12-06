using System.Numerics;
namespace SantaRobotStudio.Core;

// Generic illustrative chain; never use for physical motion.
public static class PreviewKinematics
{
    private static readonly float[] Lengths = [450,650,550,200,160,120];
    private static readonly Vector3[] Axes = [Vector3.UnitZ,Vector3.UnitY,Vector3.UnitY,Vector3.UnitZ,Vector3.UnitY,Vector3.UnitZ];
    public static Vector3[] Chain(double[] q)
    {
        if(q.Length!=6 || q.Any(v=>!double.IsFinite(v))) throw new ArgumentException("Six finite angles required.");
        var t=Matrix4x4.Identity;
        var points=new Vector3[7];
        for(int i=0;i<6;i++){
            t=Matrix4x4.CreateFromAxisAngle(Axes[i],(float)(q[i]*Math.PI/180))*t;
            t=Matrix4x4.CreateTranslation(0,0,Lengths[i])*t;
            points[i+1]=t.Translation;
        }
        return points;
    }
    public static Vector3 Forward(double[] q)=>Chain(q)[6];
    public static bool FloorWarning(double[] q)=>Chain(q).Skip(1).Any(p=>p.Z<0);
    public static bool TryInverse(Vector3 target,double[] seed,C8Profile profile,out double[] result)
    {
        result=(double[])seed.Clone();
        if(!float.IsFinite(target.X)||!float.IsFinite(target.Y)||!float.IsFinite(target.Z))return false;
        for(int k=0;k<200;k++){
            var p=Forward(result);var error=target-p;
            if(error.Length()<1f)return !FloorWarning(result);
            for(int j=0;j<6;j++){
                var trial=(double[])result.Clone();trial[j]+=0.1;
                var derivative=(Forward(trial)-p)/0.1f;
                double step=Vector3.Dot(derivative,error)/(derivative.LengthSquared()+20f);
                var limits=profile.Limits[j];
                result[j]=Math.Clamp(result[j]+Math.Clamp(step*.25,-3,3),limits.Minimum,limits.Maximum);
            }
        }
        return false;
    }
}
