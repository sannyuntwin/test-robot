using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Controls;

namespace SantaRobotStudio.App;

// Illustrative geometry only. Not a calibrated C8 model.
public sealed class RobotPreview : Viewport3D
{
    private readonly Model3DGroup _arm = new();
    public RobotPreview()
    {
        Camera = new PerspectiveCamera(new Point3D(4,-6,4),new Vector3D(-4,6,-3),new Vector3D(0,0,1),42);
        var scene = new Model3DGroup();
        scene.Children.Add(new AmbientLight(Colors.Gray));
        scene.Children.Add(new DirectionalLight(Colors.White,new Vector3D(-1,2,-3)));
        scene.Children.Add(_arm);
        Children.Add(new ModelVisual3D { Content=scene });
        RenderPose(new double[6]);
    }
    public void RenderPose(double[] q)
    {
        _arm.Children.Clear();
        var t = Matrix3D.Identity;
        double[] lengths = [0.45,0.65,0.55,0.20,0.16,0.12];
        Vector3D[] axes = [new(0,0,1),new(0,1,0),new(0,1,0),new(0,0,1),new(0,1,0),new(0,0,1)];
        _arm.Children.Add(Box(Matrix3D.Identity,0.34,0.34,0.12,Colors.DimGray));
        for(int i=0;i<6;i++)
        {
            var rotation = Matrix3D.Identity;
            rotation.Rotate(new Quaternion(axes[i],q[i]));
            rotation.Append(t);
            t=rotation;
            _arm.Children.Add(Box(t,0.12,0.12,lengths[i],i%2==0?Colors.Orange:Colors.LightGray));
            var advance=Matrix3D.Identity;
            advance.Translate(new Vector3D(0,0,lengths[i]));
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
