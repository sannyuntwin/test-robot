using RCAPINet;
internal static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        if(args.Length!=1 || !File.Exists(args[0])) return 2;
        try
        {
            using var spel=new Spel();
            Console.WriteLine("Initializing Epson API...");
            spel.Initialize();
            Console.WriteLine("Opening test project...");
            spel.Project=args[0];
            Console.WriteLine("Compiling...");
            spel.BuildProject();
            Console.WriteLine("Build complete.");
            return 0;
        }
        catch(Exception ex){Console.Error.WriteLine(ex.ToString());return 1;}
    }
}
