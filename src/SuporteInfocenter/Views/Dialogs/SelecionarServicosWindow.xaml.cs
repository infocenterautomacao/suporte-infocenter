using System.Collections.Generic;
using System.Linq;
using System.ServiceProcess;
using System.Windows;

namespace SuporteInfocenter.Views.Dialogs
{
    public partial class SelecionarServicosWindow : Window
    {
        public class ItemSrv
        {
            public string Nome { get; set; }
            public bool Selecionado { get; set; } = true;
            public ServiceController Servico { get; set; }
        }

        private readonly List<ItemSrv> _itens;
        public List<ServiceController> ServicosSelecionados { get; private set; } = new List<ServiceController>();

        public SelecionarServicosWindow(List<ServiceController> servicos)
        {
            InitializeComponent();
            _itens = servicos.Select(s => new ItemSrv { Nome = $"{s.ServiceName} ({s.Status})", Servico = s, Selecionado = true }).ToList();
            ListaServicos.ItemsSource = _itens;
        }

        private void BtnOk_Click(object sender, RoutedEventArgs e)
        {
            ServicosSelecionados = _itens.Where(i => i.Selecionado).Select(i => i.Servico).ToList();
            DialogResult = true;
            Close();
        }

        private void BtnCancelar_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }
    }
}
