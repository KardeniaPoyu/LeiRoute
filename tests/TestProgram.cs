using System;
namespace LeiRoute {
    static class TestProgram {
        [STAThread]
        static void Main(string[] args) {
            if (args.Length == 1 && args[0] == "--windows") {
                WindowsSmoke.Run();
                return;
            }
            RelayTests.Run();
            Console.WriteLine("Relay tests passed");
            RouteTests.Run();
            Console.WriteLine("Route tests passed");
            ProfileTests.Run();
            Console.WriteLine("Profile and activity tests passed");
            DiscoveryTests.Run();
            Console.WriteLine("Automatic discovery tests passed");
        }
    }
}
