using System;
namespace LeiRoute {
    static class TestProgram {
        [STAThread]
        static void Main() {
            RelayTests.Run();
            Console.WriteLine("Relay tests passed");
            RouteTests.Run();
            Console.WriteLine("Route tests passed");
        }
    }
}
