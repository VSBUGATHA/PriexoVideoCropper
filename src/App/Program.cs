using System;
using System.Windows;

namespace PriexoVideoCropper.App
{
    public static class Program
    {
        [STAThread]
        public static void Main(string[] args)
        {
            var app = new Application();
            app.ShutdownMode = ShutdownMode.OnMainWindowClose;
            string initialPath = (args != null && args.Length > 0) ? args[0] : null;
            var window = new MainWindow(initialPath);
            app.Run(window);
        }
    }
}
