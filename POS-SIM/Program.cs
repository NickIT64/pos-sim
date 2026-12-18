namespace POS_SIM
{
    internal static class Program
    {
        [STAThread]
        static void Main()
        {
            ApplicationConfiguration.Initialize();

            // No main form on purpose. Closing lane 1 used to kill lanes 2 to 4 with it.
            // The app now exits when the last register closes (see RegisterControlServer.Unregister).
            RegisterControlServer.OpenRegister();
            Application.Run();
        }
    }
}
