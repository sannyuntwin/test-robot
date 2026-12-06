using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Controls;
using SantaRobotStudio.Core;

namespace SantaRobotStudio.App;

// Illustrative geometry only: links scaled to the selected model's catalog reach
// (PreviewKinematics.LinkLengths). Not a calibrated model of the robot.
public sealed class RobotPreview : Viewport3D
{
    private static readonly Vector3D[] Axes = [new(0,0,1),new(0,1,0),new(0,1,0),new(0,0,1),new(0,1,0),new(0,0,1)];
    private readonly Model3DGroup _arm = new();
    private double[] _lengths = [];
    private double[] _pose = new double[6];
    private double _scale = 1;

    public RobotPreview()
    {
        var scene = new Model3DGroup();
        scene.Children.Add(new AmbientLight(Colors.Gray));
        scene.Children.Add(new DirectionalLight(Colors.White,new Vector3D(-1,2,-3)));
        scene.Children.Add(_arm);
        Children.Add(new ModelVisual3D { Content=scene });
        SetModel(null);
    }

    /// <summary>Shows the arm proportions for <paramref name="profile"/> (null: generic arm) and redraws the last pose.</summary>
    public void SetModel(C8Profile? profile)
    {
        _lengths = PreviewKinematics.LinkLengths(profile).Select(l => l / 1000.0).ToArray();
        // Frame the camera to the arm's straight-up height; the generic arm (2.13 m) keeps the original view.
        _scale = _lengths.Sum() / 2.13;
        Camera = new PerspectiveCamera(new Point3D(4*_scale,-6*_scale,4*_scale),new Vector3D(-4,6,-3),new Vector3D(0,0,1),42);
        RenderPose(_pose);
    }

    public void RenderPose(double[] q)
    {
        _pose = (double[])q.Clone();
        _arm.Children.Clear();
        var t = Matrix3D.Identity;
        double w = 0.12 * _scale;
        _arm.Children.Add(Box(Matrix3D.Identity,0.34*_scale,0.34*_scale,0.12*_scale,Colors.DimGray));
        for(int i=0;i<6;i++)
        {
            var rotation = Matrix3D.Identity;
            rotation.Rotate(new Quaternion(Axes[i],q[i]));
            rotation.Append(t);
            t=rotation;
            _arm.Children.Add(Box(t,w,w,_lengths[i],i%2==0?Colors.Orange:Colors.LightGray));
            var advance=Matrix3D.Identity;
            advance.Translate(new Vector3D(0,0,_lengths[i]));
            advance.Append(t);
            t=advance;
        }
    }
    private static GeometryModel3D Box(Matrix3D transform,double x,double y,double z,Color color)
    {
        var m=new MeshGeometry3D();
        Point3D[] p=[new(-x,-y,0),new(x,-y,0),new(x,y,0),new(-x,y,0),new(-x,-y,z),new(x,-y,z),new(x,y,z),new(-x,y,z)];
        foreach(var v in p)m.Positions.Add(transform.Transform(v));
        foreach(int n in new[]{0,2,1,0,3,2,4,5,6,4,6,7,0,1,5,0,5,4,1,2,6,1,6,5,2,3,7,2,7,6,3,0,4,3,4,7})m.TriangleIndices.Add(n);
        var mat=new DiffuseMaterial(new SolidColorBrush(color));
        return new GeometryModel3D(m,mat){BackMaterial=mat};
    }
}
