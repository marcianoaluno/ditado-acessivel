using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace InstaladorDitado
{
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            string meuNome = Path.GetFileNameWithoutExtension(Application.ExecutablePath);
            bool desinstalar = meuNome.IndexOf("Desinstalar", StringComparison.OrdinalIgnoreCase) >= 0
                || (args.Length > 0 && args[0] == "/desinstalar");
            Application.Run(new JanelaInstalador(desinstalar));
        }
    }

    public class JanelaInstalador : Form
    {
        const string NomePrograma = "Ditado Acessível";
        Panel painel;
        Button btnVoltar, btnAvancar, btnCancelar;
        int pagina;
        TextBox caixaPasta;
        CheckBox chkAtalho, chkAbrir;
        ProgressBar progresso;
        Label rotuloProgresso;
        bool desinstalar;
        string pastaInstalacao;

        public JanelaInstalador(bool desinstalar)
        {
            this.desinstalar = desinstalar;
            Text = desinstalar ? "Desinstalar " + NomePrograma : "Instalar " + NomePrograma;
            Width = 680; Height = 520;
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Segoe UI", 12);
            MaximizeBox = false; MinimizeBox = false;

            painel = new Panel { Location = new Point(15, 15), Width = 630, Height = 380 };
            Controls.Add(painel);

            btnVoltar = Botao("&Voltar", 15, 415, 140);
            btnVoltar.Click += (s, e) => { if (pagina > 0) MostrarPagina(pagina - 1); };
            btnAvancar = Botao("&Avançar", 360, 415, 140);
            btnAvancar.Click += (s, e) => Avancar();
            btnCancelar = Botao("&Cancelar", 515, 415, 130);
            btnCancelar.Click += (s, e) => Close();
            Controls.Add(btnVoltar); Controls.Add(btnAvancar); Controls.Add(btnCancelar);
            CancelButton = btnCancelar;

            pastaInstalacao = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Programs", "Ditado Acessível");
            if (desinstalar) pastaInstalacao = Path.GetDirectoryName(Application.ExecutablePath);

            MostrarPagina(0);
            Shown += (s, e) => btnAvancar.Focus();
        }

        Button Botao(string texto, int x, int y, int largura)
        {
            return new Button { Text = texto, Location = new Point(x, y), Width = largura, Height = 46, Font = new Font("Segoe UI", 12) };
        }
        Label Rotulo(string texto, int y, int altura = 35)
        {
            return new Label { Text = texto, Location = new Point(0, y), Width = 620, Height = altura, Font = new Font("Segoe UI", 12) };
        }
        TextBox TextoLongo(string texto, int y, int altura)
        {
            return new TextBox
            {
                Multiline = true, ReadOnly = true, Text = texto,
                Location = new Point(0, y), Width = 620, Height = altura,
                Font = new Font("Segoe UI", 12), AccessibleName = "Texto desta etapa"
            };
        }

        void MostrarPagina(int p)
        {
            pagina = p;
            painel.Controls.Clear();
            btnVoltar.Enabled = p > 0 && p < 3;
            btnCancelar.Enabled = p < 3;
            if (desinstalar)
            {
                if (p == 0)
                {
                    painel.Controls.Add(Rotulo("Desinstalar o " + NomePrograma, 0));
                    painel.Controls.Add(TextoLongo(
                        "Este assistente remove o " + NomePrograma + " do computador.\r\n\r\n" +
                        "O modelo de voz baixado fica guardado na sua pasta de dados, " +
                        "caso você instale de novo depois. Nenhum leitor de tela é mexido.\r\n\r\n" +
                        "Aperte o botão Desinstalar para continuar.", 45, 220));
                    btnAvancar.Text = "&Desinstalar";
                }
                else if (p == 3)
                {
                    painel.Controls.Add(Rotulo("Removendo...", 0));
                    progresso = new ProgressBar { Location = new Point(0, 60), Width = 620, Height = 30, AccessibleName = "Progresso da remoção" };
                    rotuloProgresso = Rotulo("Removendo o programa...", 110);
                    painel.Controls.Add(progresso); painel.Controls.Add(rotuloProgresso);
                    btnAvancar.Enabled = false; btnVoltar.Enabled = false; btnCancelar.Enabled = false;
                }
                else
                {
                    painel.Controls.Add(Rotulo("Pronto!", 0));
                    painel.Controls.Add(TextoLongo("O " + NomePrograma + " foi removido do computador.\r\n\r\nObrigado por usar. Criado por Marciano dos Santos.", 45, 160));
                    btnAvancar.Text = "&Concluir";
                    btnAvancar.Enabled = true;
                }
                btnAvancar.Focus();
                return;
            }

            switch (p)
            {
                case 0:
                    painel.Controls.Add(Rotulo("Bem-vindo ao instalador do " + NomePrograma, 0));
                    painel.Controls.Add(TextoLongo(
                        "O " + NomePrograma + " escreve o que você fala, em português e já com pontuação, onde o cursor está em qualquer programa. Aperte Control Shift D, fale, aperte de novo e o texto aparece.\r\n\r\nMotor Whisper leve e livre, rodando no seu computador, sem conta, sem token e sem mensalidade. Na primeira vez ele baixa o modelo, cerca de 190 megabytes, pelo botão Preparar modelo de voz dentro do programa.\r\n\r\nCriado por Marciano dos Santos.\r\n\r\nAperte Avançar para continuar.", 45, 260));
                    btnAvancar.Text = "&Avançar";
                    break;
                case 1:
                    painel.Controls.Add(Rotulo("Onde instalar", 0));
                    painel.Controls.Add(Rotulo("Pasta de instalação:", 50));
                    caixaPasta = new TextBox
                    {
                        Text = pastaInstalacao, Location = new Point(0, 90), Width = 470,
                        Font = new Font("Segoe UI", 12), AccessibleName = "Pasta de instalação"
                    };
                    var procurar = Botao("&Procurar...", 480, 85, 140);
                    procurar.Click += (s, e) =>
                    {
                        using (var dlg = new FolderBrowserDialog { Description = "Escolha a pasta de instalação" })
                            if (dlg.ShowDialog(this) == DialogResult.OK)
                                caixaPasta.Text = Path.Combine(dlg.SelectedPath, "Ditado Acessível");
                    };
                    chkAtalho = new CheckBox
                    {
                        Text = "Criar atalho na área de trabalho",
                        Location = new Point(0, 160), Width = 500, Font = new Font("Segoe UI", 12), Checked = true
                    };
                    painel.Controls.Add(caixaPasta); painel.Controls.Add(procurar); painel.Controls.Add(chkAtalho);
                    painel.Controls.Add(TextoLongo("Não precisa de senha de administrador. O programa fica só na sua conta do Windows.", 220, 80));
                    btnAvancar.Text = "&Avançar";
                    break;
                case 2:
                    pastaInstalacao = caixaPasta != null ? caixaPasta.Text.Trim() : pastaInstalacao;
                    painel.Controls.Add(Rotulo("Pronto para instalar", 0));
                    painel.Controls.Add(TextoLongo(
                        "O " + NomePrograma + " será instalado em:\r\n" + pastaInstalacao + "\r\n\r\n" +
                        (chkAtalho != null && chkAtalho.Checked ? "Um atalho será criado na área de trabalho.\r\n\r\n" : "") +
                        "Aperte o botão Instalar para começar.", 45, 220));
                    btnAvancar.Text = "&Instalar";
                    break;
                case 3:
                    painel.Controls.Add(Rotulo("Instalando...", 0));
                    progresso = new ProgressBar { Location = new Point(0, 60), Width = 620, Height = 30, AccessibleName = "Progresso da instalação" };
                    rotuloProgresso = Rotulo("Copiando os arquivos...", 110);
                    painel.Controls.Add(progresso); painel.Controls.Add(rotuloProgresso);
                    btnAvancar.Enabled = false; btnVoltar.Enabled = false; btnCancelar.Enabled = false;
                    break;
                case 4:
                    painel.Controls.Add(Rotulo("Instalação concluída!", 0));
                    painel.Controls.Add(TextoLongo(
                        "O " + NomePrograma + " foi instalado e já pode ser usado.\r\n\r\n" +
                        "Ao abrir, aperte Preparar modelo de voz na primeira vez. Depois, em qualquer programa, aperte Control Shift D, fale e aperte de novo para o texto aparecer com pontuação.\r\n\r\nBom programa!", 45, 200));
                    chkAbrir = new CheckBox
                    {
                        Text = "Abrir o " + NomePrograma + " agora",
                        Location = new Point(0, 270), Width = 500, Font = new Font("Segoe UI", 12), Checked = true
                    };
                    painel.Controls.Add(chkAbrir);
                    btnAvancar.Text = "&Concluir";
                    btnAvancar.Enabled = true;
                    break;
            }
            btnAvancar.Focus();
        }

        void Avancar()
        {
            if (desinstalar)
            {
                if (pagina == 0) { MostrarPagina(3); new Thread(Desinstalar) { IsBackground = true }.Start(); }
                else Close();
                return;
            }
            if (pagina < 2) MostrarPagina(pagina + 1);
            else if (pagina == 2) { MostrarPagina(3); new Thread(Instalar) { IsBackground = true }.Start(); }
            else if (pagina == 4)
            {
                if (chkAbrir != null && chkAbrir.Checked)
                {
                    try { Process.Start(Path.Combine(pastaInstalacao, "DitadoAcessivel.exe")); } catch { }
                }
                Close();
            }
        }

        void Progresso(int porcentagem, string texto)
        {
            if (InvokeRequired) { BeginInvoke(new Action(() => Progresso(porcentagem, texto))); return; }
            if (progresso != null) progresso.Value = Math.Max(0, Math.Min(100, porcentagem));
            if (rotuloProgresso != null) rotuloProgresso.Text = texto;
        }

        void Instalar()
        {
            try
            {
                Directory.CreateDirectory(pastaInstalacao);
                Directory.CreateDirectory(Path.Combine(pastaInstalacao, "motor"));
                Directory.CreateDirectory(Path.Combine(pastaInstalacao, "motor"));
                using (var recurso = Assembly.GetExecutingAssembly().GetManifestResourceStream("payload.zip"))
                using (var zip = new ZipArchive(recurso, ZipArchiveMode.Read))
                {
                    int i = 0;
                    foreach (var entrada in zip.Entries)
                    {
                        i++;
                        string nomeEntrada = entrada.FullName.Replace('/', Path.DirectorySeparatorChar);
                        string destino = Path.GetFullPath(Path.Combine(pastaInstalacao, nomeEntrada));
                        // Entrada de pasta do zip (termina em barra, sem nome de
                        // arquivo): só cria a pasta. Extrair pasta como arquivo
                        // dava erro e parava a instalação antes da hora certa.
                        if (string.IsNullOrEmpty(entrada.Name))
                        {
                            Directory.CreateDirectory(destino);
                            continue;
                        }
                        Directory.CreateDirectory(Path.GetDirectoryName(destino));
                        entrada.ExtractToFile(destino, true);
                        Progresso(i * 80 / Math.Max(1, zip.Entries.Count), "Copiando " + entrada.Name + "...");
                    }
                }
                Progresso(85, "Criando o desinstalador...");
                string desinstalador = Path.Combine(pastaInstalacao, "Desinstalar.exe");
                try { File.Copy(Application.ExecutablePath, desinstalador, true); } catch { }

                Progresso(90, "Registrando no Windows...");
                using (var chave = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\DitadoAcessivel"))
                {
                    chave.SetValue("DisplayName", NomePrograma);
                    chave.SetValue("DisplayVersion", "1.6");
                    chave.SetValue("Publisher", "Marciano dos Santos");
                    chave.SetValue("InstallLocation", pastaInstalacao);
                    chave.SetValue("UninstallString", "\"" + desinstalador + "\"");
                    chave.SetValue("DisplayIcon", Path.Combine(pastaInstalacao, "DitadoAcessivel.exe"));
                    chave.SetValue("NoModify", 1);
                    chave.SetValue("NoRepair", 1);
                }

                if (chkAtalho != null && chkAtalho.Checked)
                {
                    Progresso(95, "Criando atalho na área de trabalho...");
                    CriarAtalho(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), NomePrograma + ".lnk"),
                        Path.Combine(pastaInstalacao, "DitadoAcessivel.exe"), pastaInstalacao);
                }
                string menuIniciar = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), NomePrograma + ".lnk");
                CriarAtalho(menuIniciar, Path.Combine(pastaInstalacao, "DitadoAcessivel.exe"), pastaInstalacao);

                Progresso(100, "Instalação concluída.");
                BeginInvoke(new Action(() => MostrarPagina(4)));
            }
            catch (Exception ex)
            {
                BeginInvoke(new Action(() =>
                {
                    MessageBox.Show(this, "Não consegui instalar: " + ex.Message, "Erro na instalação");
                    MostrarPagina(2);
                }));
            }
        }

        void Desinstalar()
        {
            try
            {
                Progresso(30, "Removendo atalhos...");
                try { File.Delete(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), NomePrograma + ".lnk")); } catch { }
                try { File.Delete(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), NomePrograma + ".lnk")); } catch { }
                Progresso(60, "Removendo registro...");
                try { Registry.CurrentUser.DeleteSubKeyTree(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\DitadoAcessivel", false); } catch { }
                Progresso(90, "Removendo arquivos...");
                // Apaga a pasta depois que este desinstalador fechar.
                string comando = "/c ping 127.0.0.1 -n 3 > nul & rmdir /s /q \"" + pastaInstalacao + "\"";
                Process.Start(new ProcessStartInfo("cmd.exe", comando) { CreateNoWindow = true, UseShellExecute = false });
                Progresso(100, "Remoção concluída.");
                BeginInvoke(new Action(() => MostrarPagina(4)));
            }
            catch (Exception ex)
            {
                BeginInvoke(new Action(() => MessageBox.Show(this, "Não consegui remover: " + ex.Message, "Erro")));
            }
        }

        static void CriarAtalho(string caminhoAtalho, string destino, string pastaTrabalho)
        {
            try
            {
                var tipo = Type.GetTypeFromProgID("WScript.Shell");
                dynamic shell = Activator.CreateInstance(tipo);
                dynamic atalho = shell.CreateShortcut(caminhoAtalho);
                atalho.TargetPath = destino;
                atalho.WorkingDirectory = pastaTrabalho;
                atalho.Description = NomePrograma + ", por Marciano dos Santos";
                atalho.Save();
            }
            catch { }
        }
    }
}
