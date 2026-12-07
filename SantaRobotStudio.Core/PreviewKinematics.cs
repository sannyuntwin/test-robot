using System.Numerics;
namespace SantaRobotStudio.Core;

// Standard 6-axis arm; never use for physical motion.
// Zero pose follows the Epson 6-axis convention, with Z up: the column and the upper arm (J2)
// point straight up, and the forearm and wrist (J3 onward) reach out along +X.
// Positive J2 tilts the upper arm back (-X); positive J3 lifts the forearm.
// With a model profile, links 2–6 are scaled to the catalog flange reach
// (base column fixed). It is still not a calibrated model of the robot.
public static class PreviewKinematics
{
    private static readonly float[] GenericLengths = [450,650,550,200,160,120];
    private const float BaseHeightMm = 400;
    public static readonly Vector3[] JointAxes = [Vector3.UnitZ,-Vector3.UnitY,-Vector3.UnitY,Vector3.UnitX,-Vector3.UnitY,Vector3.UnitX];
    private static readonly Vector3[] Travel = [Vector3.UnitZ,Vector3.UnitZ,Vector3.UnitX,Vector3.UnitX,Vector3.UnitX,Vector3.UnitX];

    /// <summary>
    /// Link lengths in mm. Null profile: the generic chain. Otherwise a fixed base column
    /// and links 2–6 scaled so their sum equals the model's catalog flange reach.
    /// </summary>
    public static float[] LinkLengths(C8Profile? profile)
    {
        if (profile == null) return (float[])GenericLengths.Clone();
        float arm = GenericLengths.Skip(1).Sum();
        float scale = profile.FlangeReachMm / arm;
        return [BaseHeightMm, ..GenericLengths.Skip(1).Select(l => l * scale)];
    }

    /// <summary>Pivot frame for each joint, then the tool frame.</summary>
    public static Matrix4x4[] Frames(double[] q, C8Profile? profile = null)
    {
        if(q.Length!=6 || q.Any(v=>!double.IsFinite(v))) throw new ArgumentException("Six finite angles required.");
        var lengths=LinkLengths(profile);
        var frames=new Matrix4x4[7];
        var t=Matrix4x4.Identity;
        for(int i=0;i<6;i++){
            t=Matrix4x4.CreateFromAxisAngle(JointAxes[i],(float)(q[i]*Math.PI/180))*t;
            frames[i]=t;
            t=Matrix4x4.CreateTranslation(Travel[i]*lengths[i])*t;
        }
        frames[6]=t;
        return frames;
    }

    public static Vector3[] Chain(double[] q, C8Profile? profile = null)
    {
        var frames=Frames(q, profile);
        var points=new Vector3[7];
        for(int i=0;i<6;i++) points[i]=frames[i].Translation;
        points[6]=frames[6].Translation;
        return points;
    }
    public static Vector3 Forward(double[] q, C8Profile? geometry = null)=>Chain(q, geometry)[6];
    public static bool FloorWarning(double[] q, C8Profile? geometry = null)=>Chain(q, geometry).Skip(1).Any(p=>p.Z<0);

    /// <summary>Position-only IK within <paramref name="profile"/>'s joint limits, using that model's preview geometry.</summary>
    public static bool TryInverse(Vector3 target,double[] seed,C8Profile profile,out double[] result)
    {
        result=(double[])seed.Clone();
        if(!float.IsFinite(target.X)||!float.IsFinite(target.Y)||!float.IsFinite(target.Z))return false;
        for(int k=0;k<200;k++){
            var p=Forward(result,profile);var error=target-p;
            if(error.Length()<1f)return !FloorWarning(result,profile);
            for(int j=0;j<6;j++){
                var trial=(double[])result.Clone();trial[j]+=0.1;
                var derivative=(Forward(trial,profile)-p)/0.1f;
                double step=Vector3.Dot(derivative,error)/(derivative.LengthSquared()+20f);
                var limits=profile.Limits[j];
                result[j]=Math.Clamp(result[j]+Math.Clamp(step*.25,-3,3),limits.Minimum,limits.Maximum);
            }
        }
        return false;
    }
}
