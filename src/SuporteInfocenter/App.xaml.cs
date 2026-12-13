using System;
using System.Net;
using System.Windows;

namespace SuporteInfocenter
{
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12 | (SecurityProtocolType)3072;
            ServicePointManager.DefaultConnectionLimit = 50;

            DispatcherUnhandledException += (s, args) =>
            {
                MessageBox.Show(
                    "Ocorreu um erro inesperado:\n\n" + args.Exception.Message,
                    "Suporte Infocenter",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
                args.Handled = true;
            };

            base.OnStartup(e);
        }
    }
}
