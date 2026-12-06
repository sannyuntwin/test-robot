namespace SantaRobotStudio.Core;

public sealed record JointRange(double Minimum, double Maximum)
{
    public bool Contains(double value) =>
        double.IsFinite(value) && value >= Minimum && value <= Maximum;
}

public sealed class C8Profile
{
    public string Name { get; }
    public int FlangeReachMm { get; }
    public IReadOnlyList<JointRange> Limits { get; }
    private C8Profile(string name,int reach,double j2Min,double j2Max, bool cx7 = false)
    {
        Name=name; FlangeReachMm=reach;
        Limits=Array.AsReadOnly(new JointRange[] {
            new(cx7?-180:-240,cx7?180:240),new(j2Min,j2Max),new(cx7?-63:-61,cx7?193:202),
            new(cx7?-270:-200,cx7?270:200),new(-135,135),new(cx7?-540:-360,cx7?540:360)
        });
    }
    public static IReadOnlyList<C8Profile> Models { get; } =
        Array.AsReadOnly(new[] {
            new C8Profile("C8-A701",791,-158,65),
            new C8Profile("C8-A901",981,-158,65),
            new C8Profile("C8-A1401",1480,-135,55),
            // Epson CX-A series manual, section 5.1.2. Catalog maxima only;
            // installed controller limits and safety configuration take precedence.
            new C8Profile("CX7-A901",983,-155,67,true)
        });
    public bool IsWithinLimits(IReadOnlyList<double> q) =>
        q.Count == 6 && Enumerable.Range(0, 6).All(i => Limits[i].Contains(q[i]));

    /// <summary>
    /// Finds the profile for a model string reported by the controller
    /// (e.g. "C8-A901S" matches "C8-A901"). Returns null when no profile fits.
    /// </summary>
    public static C8Profile? Match(string? controllerModel)
    {
        if (string.IsNullOrWhiteSpace(controllerModel)) return null;
        var model = controllerModel.Trim();
        return Models.FirstOrDefault(p =>
            model.Equals(p.Name, StringComparison.OrdinalIgnoreCase) ||
            (p.Name == "CX7-A901"
                ? model.Equals("CX7-A901S", StringComparison.OrdinalIgnoreCase)
                : model.StartsWith(p.Name, StringComparison.OrdinalIgnoreCase)));
    }

    public override string ToString() => Name;

    public void Validate(IReadOnlyList<double> q)
    {
        if(q.Count!=6) throw new ArgumentException("Six joint angles required.");
        for(int i=0;i<6;i++)
            if(!Limits[i].Contains(q[i]))
                throw new ArgumentOutOfRangeException(nameof(q),
                    $"{Name}: J{i+1} outside catalog range [{Limits[i].Minimum}, {Limits[i].Maximum}].");
    }
}
