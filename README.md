# Suporte Infocenter

## Changelog
### Versão 2.0.5.0
- **Nova Rotina — Criar e Configurar PDV OFF (`C:\UpSystem\PDV_OFF`):**
  - Cria e configura a pasta `PDV_OFF` aproveitando os arquivos já existentes no diretório local do UpSystem (`UpSystem.exe`, `Iniciar.Exe`, DLLs, INIs, imagens e ícones), sem embutir nem baixar arquivos externos.
  - Configura automaticamente `PDV_OFF\Conf.INI` (`SRV=LOCAL`, `TIPO_ESTACAO=PDV SUPER`, `BNC=<Origem>\Dados\DADOS.FDB`, `LIB`, `IMAGEM`, `ICONE`) e `PDV_OFF\ConfigArquivos.ini` (`exeLocal`, `exeRemoto` detectado automaticamente e editável, `BloqueiaVariosProcessos=S`).
  - Criação opcional do atalho **Infocenter PDV** na Área de Trabalho e no Menu Iniciar.
  - Exibe orientação clara pós-configuração sobre a base `DADOS.FDB` (base limpa do FTP, alerta sobre base em uso apenas se o terminal anterior não for mais usado como PDV OFF e recomendação de gerar direto no servidor evitando VPN), com atalho para abrir a pasta `Dados`.

### Versão 2.0.4.0
- **Changelog integrado no aplicativo (buscando direto do GitHub):** adicionado o botão **Changelog** no rodapé da barra lateral, que lê em tempo real o `README.md` do repositório GitHub e exibe todas as versões formatadas em cards limpos (com fallback automático para o changelog embutido caso esteja offline ou em cache do CDN).
- **Janela "O que há de novo nessa atualização":** assim que o aplicativo é atualizado (via auto-update com `--pos-update` ou troca de versão detectada pelo `config.ini`), exibe automaticamente o resumo das novidades da versão instalada, com botão para expandir o histórico completo.

### Versão 2.0.3.0
- **Fluxo de Atualização Local (Força de Vendas e UpSystem):**
  - Corrigida a ordem ao atualizar o **Servidor Força de Vendas**: os serviços Windows (`Forca*` / `Força*`) agora são parados **antes** da verificação de processos soltos, evitando que o NSSM reinicie o executável no meio do processo.
  - Após extrair e aplicar a atualização do Força de Vendas, o app lista nominalmente os serviços que foram parados e pergunta se deseja **iniciar novamente aqueles serviços** (de forma assíncrona, com confirmação final).
  - Para o **UpSystem** (ou Força de Vendas rodando como aplicação), após aplicar a atualização o app pergunta se deseja **abrir o executável imediatamente**.

### Versão 2.0.2.0
- **Suporte Acesso Remoto Infocenter (Master Remote) na aba Downloads:** adicionado download do `Instalador Suporte Infocenter.exe` via `https://bit.ly/inforemoto`, com resolução automática do redirecionamento do `bit.ly` e conversão direta do Google Drive para download binário real com barra de progresso (`KB/s`, `%` e `ETA`).
- **Checkup do Acesso Remoto:** o Checkup agora verifica automaticamente a instalação em `C:\Program Files (x86)\MasterRemote` (`MasterRemote.exe` / `MasterService.exe`) e o status operacional dos dois serviços Windows (**`MasterNGRemote`** e **`MasterRemoteWService`**), oferecendo botões de ação rápida (**Baixar e Instalar** ou **Iniciar Serviços**).
- **Gerenciador de Ações (Popup):** adicionados os serviços `MasterNGRemote` e `MasterRemoteWService` para iniciar, parar ou reiniciar rapidamente.

### Versão 2.0.1.0
- **Seleção inteligente de instâncias ao atualizar (multi-usuário / multi-pasta):** ao atualizar o UpSystem ou Servidor Força de Vendas, o app agora exibe uma janela listando todas as instâncias em execução com **PID**, **Usuário** e **Diretório de origem** (`MESMA PASTA` vs `OUTRA PASTA`). Somente os processos que pertencem à pasta que está sendo atualizada vêm marcados por padrão, evitando encerrar instâncias de outros usuários ou empresas rodando em outros diretórios.
- **Abertura automática pós-atualização:** após extrair e aplicar a atualização com sucesso, o app agora pergunta se deseja **abrir o sistema imediatamente** (ou **reiniciar os serviços parados**, no caso do Força de Vendas como serviço).

### Versão 2.0.0.0
- **Reconstrução completa em C# WPF (.NET Framework 4.8):** migração do arquivo único WinForms (`AtualizadorGUI.cs` em C# 5) para arquitetura modular moderna (`src/SuporteInfocenter/`) compilada via `dotnet build`, mantendo executável único leve (~360 KB) e zero dependências em Windows 10/11.
- **Novo Layout e Navegação Lateral (Sidebar):** janela redimensionável com tema escuro moderno Infocenter e 6 seções organizadas (*Checkup*, *Downloads*, *Atualizador Local*, *Firebird*, *Rotinas & Sistema* e *Ações*).
- **Rodapé Compacto + Barra de Progresso Unificada + Log Retrátil:** o bloco fixo de log deu lugar a um rodapé inteligente com progresso em tempo real (`%`, `MB/Total`, velocidade em `KB/s` ou `MB/s`, tempo restante estimado e botão **Cancelar**) para todos os downloads e operações, além de gaveta de log expansível (`Log ▲ / ▼`).
- **Nova Tela — Checkup do Ambiente:** varredura completa verificando privilégio de Administrador, UAC, NetTime, instalação/versão/permissões/compartilhamento do UpSystem, Força de Vendas, instâncias/portas do Firebird, regras de Firewall, exclusões do Windows Defender, com botões de correção rápida e botão **Copiar Relatório**.
- **Nova Tela — Gerenciador de Firebird Nativo (sem `.bat`):**
  - Modo **Instalar Firebird 5.0 Isolado** via pacote `dependencias/Firebird_5_0.zip` (ou ZIP/pasta local) sem impactar versões anteriores (como Firebird 3.0).
  - Modo **Duplicar Instância Existente** detectando automaticamente pastas/instâncias da máquina.
  - Porta, pasta de destino e nome da instância 100% livres e editáveis (`3050`, `3051`, `3052`, etc.), com alerta visual de porta em uso, configuração automática do `firebird.conf` (`RemoteServicePort` e `DataTypeCompatibility = 3.0`), registro/início via `instsvc.exe`, recuperação `sc failure` e liberação automática no Firewall.
- **NetTime Inteligente (Assíncrono):** card dedicado com detecção de status e serviço (`NetTimeSvc`), botões dinâmicos (Instalar/Reinstalar, Sincronizar, Remover), download com progresso sem travar a interface e configuração automática de servidores NTP Brasil (`ntp.br`).
- **Controle de UAC:** detecção em tempo real no Registro do Windows com opção de Desabilitar ou Reativar o UAC e atalho para reiniciar o computador.
- **Rotinas ERP Nativas (sem CMD):** Permissões (`icacls` com SIDs universais), Compartilhamento, Firewall, Windows Defender, Cópia de Certificados/Imagens e Instalação de Serviço Força de Vendas (NSSM) integrados nativamente com feedback no rodapé.
- **Gerenciador de Processos e Serviços (Popup):** refatorado em WPF com habilitação contextual dos botões e correção definitiva do botão **Reiniciar Serviço** (parada aguardada + inicialização garantida).

### Versão 1.3.5.0
- Aba Rotinas: Adicionada opção para **Instalar NetTime** (sincronizador de hora NTP para Windows) de forma 100% silenciosa com download automático (`/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP-`).
- Aba Rotinas: Adicionada opção para **Remover NetTime** (localização dinâmica do desinstalador Inno Setup no Registro do Windows com confirmação e desinstalação silenciosa).

### Versão 1.3.4.0
- Modificação estrutural: Injetado App Manifest (`app.manifest`) nativo de elevação de privilégios (`requireAdministrator`). O SuporteInfocenter.exe agora sempre exigirá e iniciará com permissões de Administrador pelo UAC do Windows automaticamente, sendo desnecessário usar a opção 'Executar como Administrador'.
- A aba 'Ações' teve seu layout refatorado para exibir o gerenciador em uma nova Janela Flutuante (Popup).
- Implementado botão separado para 'Reiniciar Serviço' (com lógica inteligente de parada e inicialização garantida).

### Versão 1.3.3.0
- O AssemblyVersion foi alinhado com a versão do app.
- Nova aba: Ações.
- Adicionado Gerenciador de Processos nativo via WMI (Windows Management Instrumentation) para monitorar e finalizar UpSystem.exe e ForcaDeVendas.exe em uso pelos usuários.
- Adicionado controle de Serviços (Start/Stop) para serviços do Firebird e Força de Vendas.

### Versão 1.3.2.0
- Nova rotina inserida: Duplicador de instância de Firebird e modificação de porta.
- Novo download adicionado: Firebird-UpSystem (Firebird-5.0.3.1683-0-windows-x64.exe) embutido nativamente na aba Downloads.

### Versão 1.3.1.0
- Renomeado executável principal de atualizador.exe para SuporteInfocenter.exe.
- Implementada transição suave de atualização: o instalador agora apaga o executável antigo (independente do nome original) e sempre instala a nova versão com o nome definitivo (SuporteInfocenter.exe).
- Correção definitiva de codificação (Mojibake) que impedia o Windows de ler os caracteres acentuados (UTF-8 com BOM).
- Textos da interface ajustados: O título principal foi alterado de Atualização de Sistema para SUPORTE.
- A versão mostrada no rodapé agora é espelhada nativamente da versão global no código fonte.

### Versão 1.3.0.0
- Nova Aba Rotinas (Scripts embutidos).
- Instalação inteligente do Força de Vendas via NSSM incorporado.
- Reposicionamento do layout e do botão de update do próprio programa.
