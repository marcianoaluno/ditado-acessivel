using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

// Ditado Acessível, por Marciano dos Santos.
// Atalho global liga e desliga a gravação. O Whisper leve (motor livre
// whisper.cpp, embutido na pasta motor) transcreve em português já com
// pontuação, e o texto é colado onde o cursor está. Sem conta, sem token,
// sem mensalidade. O modelo (cerca de 57 MB) baixa uma vez pelo botão
// Preparar modelo, com porcentagem anunciada. 1.6: correção de palavras
// pelo exemplo do Marciano: "Mas, sei ó, é lindo demais" vira "Maceió é
// lindo demais", vírgula antes do "mas", pontuação duplicada removida e
// prompt do Whisper com frase de exemplo bem pontuada. Página principal
// só com botão Ditar, botão Limpar caixa e caixa de texto; todo o resto,
// inclusive trocar de modo, fica no menu Opções (Alt, seta para baixo).
// 1.5: trocar de modelo sem
// submenu recolhido (o Tab ficava doido lá dentro): botão Trocar modo na
// tela inicial, na ordem do Tab, e modos e atalhos direto no menu Opções,
// sem submenu. 1.4: resposta rápida
// (modelo leve padrão, decodificação gulosa sem fallback, todos os núcleos,
// silêncio cortado), só bip de início e de fim, botão Limpar visível. 1.3: tela inicial limpa,
// caixa de texto que salva sozinha e opções no menu Alt, seta para baixo.
namespace DitadoAcessivel
{
    static class Program
    {
        [STAThread]
        static void Main()
        {
            bool novo;
            using (var mutex = new Mutex(true, "DitadoAcessivelMarciano", out novo))
            {
                if (!novo)
                {
                    MessageBox.Show("O Ditado Acessível já está aberto. Use o atalho de ditado ou o ícone perto do relógio.",
                        "Ditado Acessível");
                    return;
                }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new Janela());
                GC.KeepAlive(mutex);
            }
        }
    }

    public class Janela : Form
    {
        // Dois modos: Rápido (modelo base, 57 MB) e Preciso (modelo small,
        // cerca de 190 MB, acerta bem mais os nomes). Preciso é o padrão.
        static readonly string[] NomesModo = { "Rápido, modelo leve de 57 megabytes", "Preciso, modelo maior de 190 megabytes, acerta mais" };
        static readonly string[] UrlsModelo = {
            "https://huggingface.co/ggerganov/whisper.cpp/resolve/main/ggml-base-q5_1.bin",
            "https://huggingface.co/ggerganov/whisper.cpp/resolve/main/ggml-small-q5_1.bin" };
        static readonly long[] TamanhosModelo = { 59707625, 190085487 };
        static readonly string[] ArquivosModelo = { "modelo-base.bin", "modelo-preciso.bin" };
        int modo = 0; // 1.4: Rápido é o padrão, para o texto entrar logo na caixa.

        string pastaDados = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DitadoAcessivel");
        string caminhoModelo { get { return Path.Combine(pastaDados, ArquivosModelo[modo]); } }
        string caminhoConfig { get { return Path.Combine(pastaDados, "config.txt"); } }
        string pastaMotor { get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "motor"); } }

        Button btnDitar, btnLimpar;
        TextBox caixaTexto;
        ToolStripMenuItem itemModelo, itemColar, itemAvisos, itemIniciar;
        ToolStripMenuItem[] itensAtalho, itensModo;
        int atalhoIndice = 0;
        bool colarTexto = true, avisos = true, iniciarWindows = false, carregandoTexto;
        string pastaTextoSalvo { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Ditado Acessível"); } }
        string caminhoTextoSalvo { get { return Path.Combine(pastaTextoSalvo, "texto-ditado.txt"); } }
        NotifyIcon icone;
        bool gravando, transcrevendo, baixando, sairDeVerdade;
        CancellationTokenSource cancelTranscricao;
        Process processoWhisper;
        int ultimoPercentual = -1;
        Gravador gravador = new Gravador();
        string ultimoTexto = "";

        // Atalhos oferecidos: nome, modificadores, tecla.
        static readonly string[] NomesAtalho = { "Control Shift D", "Control Alt D", "F9", "Control Shift Espaço" };
        static readonly uint[] ModsAtalho = { 0x0002 | 0x0004, 0x0002 | 0x0001, 0, 0x0002 | 0x0004 };
        static readonly uint[] TeclasAtalho = { (uint)'D', (uint)'D', 0x78, 0x20 };

        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hWnd, int id);
        [DllImport("user32.dll")] static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

        public Janela()
        {
            Directory.CreateDirectory(pastaDados);
            Text = "Ditado Acessível";
            Width = 720; Height = 690;
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Segoe UI", 12);
            MinimumSize = new Size(560, 500);

            // Página principal só com três coisas, a pedido do Marciano:
            // botão Ditar, botão Limpar caixa e a caixa de texto que salva
            // sozinha. Todo o resto fica no menu Opções, que abre com Alt
            // e seta para baixo.
            var menuPrincipal = new MenuStrip
            {
                AccessibleName = "Menu do Ditado Acessível. Aperte Alt e seta para baixo para abrir as opções",
                Font = new Font("Segoe UI", 12),
                TabStop = false
            };
            var menuOpcoes = new ToolStripMenuItem("&Opções");
            itemModelo = new ToolStripMenuItem("&Preparar modelo de voz", null, (s2, e2) => PrepararModelo());
            menuOpcoes.DropDownItems.Add(itemModelo);
            menuOpcoes.DropDownItems.Add(new ToolStripMenuItem("&Testar microfone por 3 segundos", null, (s2, e2) => TestarMicrofone()));
            menuOpcoes.DropDownItems.Add(new ToolStripMenuItem("&Copiar o texto todo", null, (s2, e2) => CopiarTextoTodo()));
            menuOpcoes.DropDownItems.Add(new ToolStripMenuItem("&Salvar o texto agora", null, (s2, e2) => SalvarTexto(true)));
            menuOpcoes.DropDownItems.Add(new ToolStripMenuItem("&Limpar a caixa de texto", null, (s2, e2) => LimparCaixaTexto()));
            menuOpcoes.DropDownItems.Add(new ToolStripSeparator());

            // 1.5: nada de submenu recolhido. O leitor anunciava "Modo de
            // precisão, recolhido" e o Tab ficava doido lá dentro, sem
            // conseguir trocar o modelo. Agora modo e atalho são itens
            // diretos do menu Opções: seta para baixo, Enter, pronto.
            // Trocar de modo é só aqui no menu; na página principal não
            // tem botão de modo, só Ditar, Limpar e a caixa de texto.
            itensModo = new ToolStripMenuItem[NomesModo.Length];
            for (int i = 0; i < NomesModo.Length; i++)
            {
                int indice = i;
                itensModo[i] = new ToolStripMenuItem("Modo " + NomesModo[i], null, (s2, e2) => EscolherModo(indice));
                menuOpcoes.DropDownItems.Add(itensModo[i]);
            }
            menuOpcoes.DropDownItems.Add(new ToolStripSeparator());

            itensAtalho = new ToolStripMenuItem[NomesAtalho.Length];
            for (int i = 0; i < NomesAtalho.Length; i++)
            {
                int indice = i;
                itensAtalho[i] = new ToolStripMenuItem("Atalho para ditar: " + NomesAtalho[i], null, (s2, e2) => EscolherAtalho(indice));
                menuOpcoes.DropDownItems.Add(itensAtalho[i]);
            }
            menuOpcoes.DropDownItems.Add(new ToolStripSeparator());

            itemColar = new ToolStripMenuItem("Colar o texto onde o cursor está", null, (s2, e2) =>
            {
                colarTexto = !colarTexto; AtualizarMenu(); SalvarConfig();
                Avisar(colarTexto ? "Colar onde o cursor está: ligado." : "Colar onde o cursor está: desligado. O texto fica só na caixa, salvo.");
            });
            menuOpcoes.DropDownItems.Add(itemColar);
            itemAvisos = new ToolStripMenuItem("Avisos sonoros e balões de estado", null, (s2, e2) =>
            {
                avisos = !avisos; AtualizarMenu(); SalvarConfig();
                Avisar(avisos ? "Avisos sonoros: ligados." : "Avisos sonoros: desligados.");
            });
            menuOpcoes.DropDownItems.Add(itemAvisos);
            itemIniciar = new ToolStripMenuItem("Iniciar com o Windows", null, (s2, e2) =>
            {
                iniciarWindows = !iniciarWindows; AtualizarMenu(); AplicarIniciarWindows(); SalvarConfig();
                Avisar(iniciarWindows ? "Iniciar com o Windows: ligado." : "Iniciar com o Windows: desligado.");
            });
            menuOpcoes.DropDownItems.Add(itemIniciar);
            menuOpcoes.DropDownItems.Add(new ToolStripSeparator());
            menuOpcoes.DropDownItems.Add(new ToolStripMenuItem("Esconder perto do relógio", null, (s2, e2) => Close()));
            menuOpcoes.DropDownItems.Add(new ToolStripMenuItem("Sair", null, (s2, e2) => { sairDeVerdade = true; Close(); }));
            menuPrincipal.Items.Add(menuOpcoes);

            var menuSobre = new ToolStripMenuItem("&Sobre");
            menuSobre.DropDownItems.Add(new ToolStripMenuItem("Sobre o criador", null, (s2, e2) => MostrarSobre()));
            menuSobre.DropDownItems.Add(new ToolStripMenuItem("Falar com o criador no WhatsApp", null, (s2, e2) => AbrirWhatsApp()));
            menuPrincipal.Items.Add(menuSobre);
            MainMenuStrip = menuPrincipal;
            Controls.Add(menuPrincipal);

            int y = 42;

            // Página principal só com três coisas, ordem do Tab fixa:
            // 1 Ditar agora, 2 Limpar caixa, 3 caixa de texto.
            // Todo o resto, inclusive trocar de modo, fica no menu
            // Opções: Alt e seta para baixo.
            btnDitar = new Button
            {
                Text = "&Ditar agora", Location = new Point(15, y), Width = 430, Height = 52,
                Anchor = AnchorStyles.Top | AnchorStyles.Left,
                Font = new Font("Segoe UI", 13),
                TabIndex = 0, TabStop = true,
                AccessibleName = "Ditar agora. Aperte para gravar, aperte de novo para parar e o texto entrar na caixa"
            };
            btnDitar.Click += (s2, e2) => AlternarDitado();
            Controls.Add(btnDitar);
            btnLimpar = new Button
            {
                Text = "&Limpar caixa", Location = new Point(460, y), Width = 225, Height = 52,
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                Font = new Font("Segoe UI", 13),
                TabIndex = 1, TabStop = true,
                AccessibleName = "Limpar caixa de texto. Apaga o texto da caixa e do arquivo salvo, deixando em branco"
            };
            btnLimpar.Click += (s2, e2) => LimparCaixaTexto();
            Controls.Add(btnLimpar); y += 64;

            caixaTexto = new TextBox
            {
                Location = new Point(15, y), Width = 670, Height = 540, Multiline = true,
                AcceptsReturn = true, AcceptsTab = false, WordWrap = true, ScrollBars = ScrollBars.Vertical,
                Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
                Font = new Font("Segoe UI", 13),
                TabIndex = 2, TabStop = true,
                AccessibleName = "Caixa de texto do ditado, salva automaticamente",
                AccessibleDescription = "O texto ditado entra aqui e salva sozinho em Documentos, pasta Ditado Acessível. Tab volta para os botões Ditar e Limpar. Todo o resto fica no menu: Alt e seta para baixo."
            };
            caixaTexto.TextChanged += (s2, e2) => { if (!carregandoTexto) SalvarTexto(false); };
            Controls.Add(caixaTexto);

            icone = new NotifyIcon
            {
                Icon = SystemIcons.Application,
                Text = "Ditado Acessível",
                Visible = true
            };
            var menu = new ContextMenuStrip();
            menu.Items.Add("Abrir o Ditado Acessível", null, (s, e) => MostrarJanela());
            menu.Items.Add("Ditar agora", null, (s, e) => AlternarDitado());
            menu.Items.Add("Sair", null, (s, e) => { sairDeVerdade = true; Close(); });
            icone.ContextMenuStrip = menu;
            icone.DoubleClick += (s, e) => MostrarJanela();

            CarregarConfig();
            CarregarTextoSalvo();
            AtualizarMenu();
            Shown += (s, e) =>
            {
                RegistrarAtalho();
                AtualizarEstadoInicial();
                caixaTexto.Focus();
                caixaTexto.SelectionStart = caixaTexto.Text.Length;
            };
            FormClosing += (s, e) =>
            {
                if (!sairDeVerdade)
                {
                    e.Cancel = true;
                    Hide();
                    Avisar("Ditado Acessível escondido perto do relógio. O atalho continua funcionando. Para sair de verdade, use Sair no ícone perto do relógio.");
                }
            };
        }

        void AtualizarMenu()
        {
            if (itensAtalho != null)
                for (int i = 0; i < itensAtalho.Length; i++) itensAtalho[i].Checked = i == atalhoIndice;
            if (itensModo != null)
                for (int i = 0; i < itensModo.Length; i++) itensModo[i].Checked = i == modo;
            if (itemColar != null) itemColar.Checked = colarTexto;
            if (itemAvisos != null) itemAvisos.Checked = avisos;
            if (itemIniciar != null) itemIniciar.Checked = iniciarWindows;
            if (itemModelo != null)
            {
                itemModelo.Enabled = !baixando;
                itemModelo.Text = "&Preparar modelo de voz do modo " + (modo == 1 ? "Preciso" : "Rápido");
            }
        }

        void EscolherAtalho(int indice)
        {
            atalhoIndice = indice;
            AtualizarMenu();
            RegistrarAtalho();
            SalvarConfig();
            Avisar("Atalho para ditar: " + NomesAtalho[atalhoIndice] + ".");
        }

        void EscolherModo(int indice)
        {
            modo = indice;
            AtualizarMenu();
            SalvarConfig();
            if (ModeloPronto())
                Avisar("Modo " + (modo == 1 ? "Preciso" : "Rápido") + " escolhido e pronto para ditar.");
            else
                Avisar("Modo " + (modo == 1 ? "Preciso" : "Rápido") + " escolhido. Falta baixar esse modelo uma vez só, cerca de " + (modo == 1 ? "190" : "57") + " megabytes: aperte Alt e seta para baixo e Enter em Preparar modelo de voz do modo " + (modo == 1 ? "Preciso" : "Rápido") + ". O download anuncia a porcentagem.");
        }

        void CopiarTextoTodo()
        {
            if (caixaTexto.Text.Trim().Length > 0) { Clipboard.SetText(caixaTexto.Text); Avisar("Texto todo copiado."); }
            else Avisar("A caixa de texto está vazia.");
        }

        void LimparCaixaTexto()
        {
            if (caixaTexto.Text.Trim().Length == 0) { Avisar("A caixa de texto já está vazia."); caixaTexto.Focus(); return; }
            carregandoTexto = true;
            caixaTexto.Clear();
            carregandoTexto = false;
            ultimoTexto = "";
            SalvarTexto(false);
            Avisar("Caixa de texto limpa.");
            caixaTexto.Focus();
        }

        void CarregarTextoSalvo()
        {
            try
            {
                if (!File.Exists(caminhoTextoSalvo)) return;
                carregandoTexto = true;
                caixaTexto.Text = File.ReadAllText(caminhoTextoSalvo, Encoding.UTF8);
                ultimoTexto = caixaTexto.Text;
                carregandoTexto = false;
            }
            catch { carregandoTexto = false; }
        }

        void SalvarTexto(bool anunciar)
        {
            try
            {
                Directory.CreateDirectory(pastaTextoSalvo);
                File.WriteAllText(caminhoTextoSalvo, caixaTexto.Text, Encoding.UTF8);
                if (anunciar) Avisar("Texto salvo em Documentos, pasta Ditado Acessível, arquivo texto-ditado.");
            }
            catch (Exception ex)
            {
                if (anunciar) Avisar("Não consegui salvar o texto: " + ex.Message);
            }
        }

        void AdicionarTextoDitado(string texto)
        {
            string atual = caixaTexto.Text;
            string separador = atual.Length == 0 || atual.EndsWith(" ") || atual.EndsWith("\n") ? "" : " ";
            carregandoTexto = true;
            caixaTexto.Text = atual + separador + texto;
            carregandoTexto = false;
            ultimoTexto = caixaTexto.Text;
            SalvarTexto(false);
            caixaTexto.SelectionStart = caixaTexto.Text.Length;
            caixaTexto.ScrollToCaret();
        }

        void AbrirWhatsApp()
        {
            try { Process.Start("https://wa.me/5582996550478"); }
            catch { Avisar("Não consegui abrir o WhatsApp."); }
        }

        void MostrarSobre()
        {
            using (var janela = new Form())
            {
                janela.Text = "Sobre o criador";
                janela.Width = 680; janela.Height = 520;
                janela.StartPosition = FormStartPosition.CenterParent;
                janela.Font = new Font("Segoe UI", 12);
                janela.MinimizeBox = false; janela.MaximizeBox = false;
                var texto = new TextBox
                {
                    Location = new Point(15, 15), Width = 630, Height = 360, Multiline = true, ReadOnly = true,
                    ScrollBars = ScrollBars.Vertical, AccessibleName = "Sobre o criador",
                    Text = "Ditado Acessível, criado por Marciano dos Santos.\r\n\r\n" +
                        "Natural de Maceió, Alagoas. Pessoa com deficiência visual, pai de Evelyn, Lucas e Eloá. " +
                        "Formado em Análise de Sistemas e em Serviço Social, pós-graduado em Docência da Educação e especialista em acessibilidade.\r\n\r\n" +
                        "Professor de informática acessível para pessoas cegas, com aulas online pelo WhatsApp. " +
                        "O Elo une pessoas, tecnologia e acessibilidade.\r\n\r\n" +
                        "Motor de voz livre whisper.cpp, modelo leve rodando no seu computador, sem conta e sem mensalidade."
                };
                janela.Controls.Add(texto);
                var btnWhats = new Button
                {
                    Text = "Falar com o criador no &WhatsApp", Location = new Point(15, 390),
                    Width = 380, Height = 48, Font = new Font("Segoe UI", 12)
                };
                btnWhats.Click += (s2, e2) => AbrirWhatsApp();
                janela.Controls.Add(btnWhats);
                var btnFechar = new Button
                {
                    Text = "&Fechar", Location = new Point(490, 390),
                    Width = 155, Height = 48, Font = new Font("Segoe UI", 12),
                    DialogResult = DialogResult.OK
                };
                janela.Controls.Add(btnFechar);
                janela.AcceptButton = btnFechar;
                janela.CancelButton = btnFechar;
                janela.Shown += (s2, e2) => texto.Focus();
                janela.ShowDialog(this);
            }
        }

        bool ModeloPronto()
        {
            try { return File.Exists(caminhoModelo) && new FileInfo(caminhoModelo).Length > TamanhosModelo[modo] - 5000000; }
            catch { return false; }
        }

        void AtualizarEstadoInicial()
        {
            if (ModeloPronto())
                Avisar("Pronto para ditar no modo " + (modo == 1 ? "Preciso" : "Rápido") + ". Aperte " + NomesAtalho[atalhoIndice] + " em qualquer programa, fale, e aperte de novo para o texto aparecer onde o cursor está.");
            else
                Avisar("Falta preparar o modelo de voz do modo " + (modo == 1 ? "Preciso, cerca de 190 megabytes" : "Rápido, cerca de 57 megabytes") + ", uma vez só. No menu Opções, com Alt e seta para baixo, aperte Preparar modelo de voz.");
        }

        void Avisar(string texto, bool balao = true)
        {
            if (InvokeRequired) { BeginInvoke(new Action(() => Avisar(texto, balao))); return; }
            // Sem rótulo de estado na página principal (só Ditar, Limpar
            // e caixa): o aviso vai no balão perto do relógio, que o
            // leitor de tela anuncia.
            if (balao && avisos && icone != null)
            {
                try { icone.ShowBalloonTip(2500, "Ditado Acessível", texto, ToolTipIcon.Info); } catch { }
            }
        }

        void Bip(int frequencia, int duracao)
        {
            if (!avisos) return;
            Task.Run(() => { try { Console.Beep(frequencia, duracao); } catch { } });
        }

        void MostrarJanela()
        {
            Show();
            WindowState = FormWindowState.Normal;
            Activate();
            caixaTexto.Focus();
            caixaTexto.SelectionStart = caixaTexto.Text.Length;
        }

        void RegistrarAtalho()
        {
            try
            {
                UnregisterHotKey(Handle, 1);
                int i = atalhoIndice;
                if (!RegisterHotKey(Handle, 1, ModsAtalho[i], TeclasAtalho[i]))
                    Avisar("Esse atalho já está em uso por outro programa. Escolha outro item Atalho para ditar no menu Opções, com Alt e seta para baixo.");
            }
            catch { }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0312 && m.WParam.ToInt32() == 1) AlternarDitado();
            base.WndProc(ref m);
        }

        void AlternarDitado()
        {
            if (transcrevendo)
            {
                Avisar("Cancelando a transcrição. O computador fica livre.");
                try { if (cancelTranscricao != null) cancelTranscricao.Cancel(); } catch { }
                try { if (processoWhisper != null && !processoWhisper.HasExited) processoWhisper.Kill(); } catch { }
                return;
            }
            if (!gravando)
            {
                if (!ModeloPronto())
                {
                    MostrarJanela();
                    Avisar("Primeiro, no menu Opções com Alt e seta para baixo, aperte Preparar modelo de voz, uma vez só. Depois o atalho dita em qualquer programa.");
                    return;
                }
                try
                {
                    gravador.Iniciar();
                    gravando = true;
                    btnDitar.Text = "&Parar e transcrever";
                    Bip(880, 150);
                    Avisar("Gravando. Fale agora. Aperte o atalho de novo para parar.", false);
                }
                catch (Exception ex)
                {
                    Avisar("Não consegui abrir o microfone: " + ex.Message + " Confira se o microfone está ligado e permitido no Windows.");
                }
            }
            else
            {
                gravando = false;
                btnDitar.Text = "&Ditar agora";
                Bip(520, 150);
                Avisar("Parou de gravar. Transcrevendo...", false);
                Task.Run(() => gravador.Parar()).ContinueWith(t =>
                {
                    try { BeginInvoke(new Action(() => Transcrever(t.Result, true))); } catch { }
                });
            }
        }

        async void TestarMicrofone()
        {
            if (gravando || transcrevendo) { Avisar("Espere o ditado atual terminar."); return; }
            if (!ModeloPronto()) { Avisar("Primeiro, no menu Opções, aperte Preparar modelo de voz."); return; }
            try
            {
                Avisar("Gravando o teste por 3 segundos. Fale alguma frase.");
                Bip(880, 150);
                gravador.Iniciar();
                await Task.Delay(3000);
                byte[] wav = await Task.Run(() => gravador.Parar());
                Bip(520, 150);
                Transcrever(wav, false);
            }
            catch (Exception ex) { Avisar("Teste falhou: " + ex.Message); }
        }

        async void Transcrever(byte[] wav, bool colar)
        {
            if (wav == null || wav.Length < 16000)
            {
                Avisar("Gravação muito curta ou sem som. Tente de novo falando perto do microfone.");
                return;
            }
            transcrevendo = true;
            cancelTranscricao = new CancellationTokenSource();
            btnDitar.Text = "&Cancelar transcrição";
            Avisar("Transcrevendo...", false);
            wav = ApararSilencio(wav);
            string arquivoWav = Path.Combine(pastaDados, "ditado.wav");
            string baseSaida = Path.Combine(pastaDados, "ditado");
            try
            {
                File.WriteAllBytes(arquivoWav, wav);
                var tarefa = Task.Run(() => RodarWhisper(arquivoWav, baseSaida));
                var limite = Task.Delay(120000, cancelTranscricao.Token);
                if (await Task.WhenAny(tarefa, limite) != tarefa)
                {
                    try { if (processoWhisper != null && !processoWhisper.HasExited) processoWhisper.Kill(); } catch { }
                    throw new Exception(cancelTranscricao.IsCancellationRequested
                        ? "transcrição cancelada por você. Pode ditar de novo, frase mais curta ajuda."
                        : "demorou mais de 2 minutos e parei para não travar. Tente uma frase mais curta.");
                }
                string texto = await tarefa;
                texto = LimparTexto(texto);
                if (texto.Length == 0)
                {
                    Avisar("Não entendi fala nenhuma. Tente de novo, falando perto do microfone e sem barulho.");
                    return;
                }
                AdicionarTextoDitado(texto);
                if (colar && colarTexto && !ContainsFocus)
                {
                    ColarNoCursor(texto);
                    Avisar("Texto colado e salvo na caixa: " + texto);
                }
                else
                {
                    if (ContainsFocus) caixaTexto.Focus();
                    Avisar("Texto na caixa, salvo: " + texto);
                }
            }
            catch (Exception ex)
            {
                Avisar("A transcrição falhou: " + ex.Message);
            }
            finally
            {
                transcrevendo = false;
                btnDitar.Text = "&Ditar agora";
            }
        }

        // Corta o silêncio do começo e do fim (deixa só 0,15s de margem):
        // menos áudio para o motor mastigar, texto mais rápido na caixa.
        static byte[] ApararSilencio(byte[] wav)
        {
            try
            {
                if (wav == null || wav.Length <= 44) return wav;
                int amostras = (wav.Length - 44) / 2;
                int primeira = -1, ultima = -1;
                for (int i = 0; i < amostras; i++)
                {
                    short v = BitConverter.ToInt16(wav, 44 + i * 2);
                    if (v > 500 || v < -500) { if (primeira < 0) primeira = i; ultima = i; }
                }
                if (primeira < 0) return wav;
                int margem = 2400; // 0,15s a 16 kHz
                int ini = Math.Max(0, primeira - margem);
                int fim = Math.Min(amostras - 1, ultima + margem);
                if (ini == 0 && fim == amostras - 1) return wav;
                int novoPcm = (fim - ini + 1) * 2;
                byte[] novo = new byte[44 + novoPcm];
                Array.Copy(wav, 0, novo, 0, 44);
                Array.Copy(wav, 44 + ini * 2, novo, 44, novoPcm);
                BitConverter.GetBytes(36 + novoPcm).CopyTo(novo, 4);
                BitConverter.GetBytes(novoPcm).CopyTo(novo, 40);
                return novo;
            }
            catch { return wav; }
        }

        string RodarWhisper(string arquivoWav, string baseSaida)
        {
            string exe = Path.Combine(pastaMotor, "whisper-cli.exe");
            if (!File.Exists(exe)) throw new Exception("motor de voz não encontrado na pasta do programa. Reinstale o Ditado Acessível.");
            try { File.Delete(baseSaida + ".txt"); } catch { }
            var psi = new ProcessStartInfo(exe)
            {
                // Rápido de verdade: decodificação gulosa (beam 1, best-of 1),
                // sem fallback de temperatura (era o que segurava 30 segundos),
                // sem tokens de não-fala, todos os núcleos e prompt curto.
                Arguments = "-m \"" + caminhoModelo + "\" -f \"" + arquivoWav + "\" -l pt -nt -otxt -of \"" + baseSaida +
                    "\" -t " + Math.Min(8, Math.Max(4, Environment.ProcessorCount)) +
                    " -bs 1 -bo 1 -nf -sns" +
                    " --prompt \"Português do Brasil, com pontuação. Maceió é lindo demais, mas faz muito calor por aqui. Marciano dos Santos, deficiente visual, cegos, acessibilidade, leitor de tela, NVDA, Dosvox, WhatsApp, Elo Voz, Alagoas, Pajuçara, Ponta Verde.\"",
                WorkingDirectory = pastaMotor,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using (var p = Process.Start(psi))
            {
                processoWhisper = p;
                try { p.PriorityClass = ProcessPriorityClass.Normal; } catch { }
                var saida = p.StandardOutput.ReadToEndAsync();
                var erro = p.StandardError.ReadToEndAsync();
                if (!p.WaitForExit(125000))
                {
                    try { p.Kill(); } catch { }
                    throw new Exception("demorou demais e parei para não travar. Tente uma frase mais curta.");
                }
                Task.WaitAll(saida, erro);
                if (!File.Exists(baseSaida + ".txt"))
                    throw new Exception("o motor não devolveu texto. " + ResumirErro(erro.Result));
                return File.ReadAllText(baseSaida + ".txt", Encoding.UTF8);
            }
        }

        static string ResumirErro(string erro)
        {
            if (string.IsNullOrWhiteSpace(erro)) return "";
            string[] linhas = erro.Trim().Split('\n');
            return linhas[linhas.Length - 1].Trim();
        }

        // Pontuação falada vira sinal, espaços e maiúscula inicial arrumados,
        // e frase sem ponto final ganha ponto.
        public static string LimparTexto(string texto)
        {
            if (string.IsNullOrWhiteSpace(texto)) return "";
            texto = texto.Replace("\r", " ").Replace("\n", " ").Trim();
            texto = Regex.Replace(texto, @"\s+", " ");
            // Correções de palavras que o modelo costuma ouvir errado,
            // principalmente os nomes e termos do dia a dia do Marciano.
            // Só troca forma errada conhecida, nunca palavra comum certa.
            var correcoes = new[]
            {
                // Exemplo real do Marciano em 28/12/2026: ele ditou
                // "Maceió é lindo demais, mas faz muito calor por aqui" e o
                // modelo quebrou Maceió em "Mas, sei ó, é". Estas regras
                // vêm primeiro, antes de qualquer outra correção.
                new[] { @"\bmas,?\s+sei\s+[óo],?\s+é\b", "Maceió é" },
                new[] { @"\bmais,?\s+sei\s+[óo],?\s+é\b", "Maceió é" },
                new[] { @"\bma,?\s+sei\s+[óo],?\s+é\b", "Maceió é" },
                new[] { @"\bmas,?\s+sei\s+[óo],?\s+(?=fica\b|está\b|tá\b|faz\b|tem\b)", "Maceió " },
                new[] { @"\bmais,?\s+sei\s+[óo],?\s+(?=fica\b|está\b|tá\b|faz\b|tem\b)", "Maceió " },
                new[] { @"\bmacei\s+[óo]\b", "Maceió" },
                new[] { @"\bmassei[óo]\b", "Maceió" },
                new[] { @"\bmasseio\b", "Maceió" },
                new[] { @"\bMaciano\b", "Marciano" },
                new[] { @"\bMarsiano\b", "Marciano" },
                new[] { @"\bMarciano de Santos\b", "Marciano dos Santos" },
                new[] { @"\bMarciano dos Santo\b", "Marciano dos Santos" },
                new[] { @"\bMarciano de Santo\b", "Marciano dos Santos" },
                new[] { @"\bmarciano\b", "Marciano" },
                new[] { @"\bda Vicente Visual\b", "deficiente visual" },
                new[] { @"\bde Vicente Visual\b", "deficiente visual" },
                new[] { @"\bVicente Visual\b", "deficiente visual" },
                new[] { @"\bdaficiente visual\b", "deficiente visual" },
                new[] { @"\bdeficiênte visual\b", "deficiente visual" },
                new[] { @"\bdeficiente visuais\b", "deficientes visuais" },
                new[] { @"\bsegos\b", "cegos" },
                new[] { @"\bsego\b", "cego" },
                new[] { @"\bsegas\b", "cegas" },
                new[] { @"\bsega\b", "cega" },
                new[] { @"\bacessivilidade\b", "acessibilidade" },
                new[] { @"\bene vê dê a\b", "NVDA" },
                new[] { @"\bem vê dê a\b", "NVDA" },
                new[] { @"\bn v d a\b", "NVDA" },
                new[] { @"\bnvda\b", "NVDA" },
                new[] { @"\bdos vox\b", "Dosvox" },
                new[] { @"\bdois vox\b", "Dosvox" },
                new[] { @"\bdos box\b", "Dosvox" },
                new[] { @"\bdosvox\b", "Dosvox" },
                new[] { @"\bwhats app\b", "WhatsApp" },
                new[] { @"\buatsap\b", "WhatsApp" },
                new[] { @"\bwhatsapp\b", "WhatsApp" },
                new[] { @"\belo voz\b", "Elo Voz" },
                new[] { @"\bmaceió\b", "Maceió" },
                new[] { @"\bmaceio\b", "Maceió" },
                new[] { @"\bpajunçara\b", "Pajuçara" },
                new[] { @"\bpaju\s+sara\b", "Pajuçara" },
                new[] { @"\bpajuçara\b", "Pajuçara" },
                new[] { @"\bponta\s+verde\b", "Ponta Verde" },
                new[] { @"\balagoas\b", "Alagoas" }
            };
            foreach (var c in correcoes)
                texto = Regex.Replace(texto, c[0], c[1], RegexOptions.IgnoreCase);
            var trocas = new[]
            {
                new[] { " ponto de interrogação", "?" }, new[] { " ponto de interrogacao", "?" },
                new[] { " ponto de exclamação", "!" }, new[] { " ponto de exclamacao", "!" },
                new[] { " ponto final", "." }, new[] { " dois pontos", ":" },
                new[] { " ponto e vírgula", ";" }, new[] { " ponto e virgula", ";" },
                new[] { " vírgula", "," }, new[] { " virgula", "," },
                new[] { " novo parágrafo", "\n\n" }, new[] { " novo paragrafo", "\n\n" },
                new[] { " nova linha", "\n" }
            };
            foreach (var t in trocas)
                texto = Regex.Replace(texto, Regex.Escape(t[0]) + @"(?=[\s\.,;:!?]|$)", t[1], RegexOptions.IgnoreCase);
            texto = Regex.Replace(texto, @"\s+([,.;:!?])", "$1");
            // Pontuação duplicada ou brigando: ",," vira ",", ",." vira ".",
            // "!!" vira "!", ".." vira "." (reticências "..." ficam).
            texto = Regex.Replace(texto, @",\s*,+", ",");
            texto = Regex.Replace(texto, @",\s*([.!?;:])", "$1");
            texto = Regex.Replace(texto, @"([.!?])\s*,+", "$1");
            texto = Regex.Replace(texto, @"!{2,}", "!");
            texto = Regex.Replace(texto, @"\?{2,}", "?");
            texto = Regex.Replace(texto, @"(?<!\.)\.\.(?!\.)", ".");
            // Vírgula antes do "mas" de oposição quando o modelo esquece:
            // "lindo demais mas faz calor" vira "lindo demais, mas faz
            // calor". Se já tem vírgula ou ponto antes, não mexe.
            texto = Regex.Replace(texto, @"(?<=\w)\s+mas\s+(?=\w)", ", mas ", RegexOptions.IgnoreCase);
            // Pontuação solta no começo da frase sai.
            texto = Regex.Replace(texto, @"^[\s,.;:!?]+", "");
            // Espaço depois da pontuação, sem quebrar reticências nem
            // número decimal tipo 1.5.
            texto = Regex.Replace(texto, @"(?<!\d)([,.;:!?])(?!\d)([^\s\n,.;:!?])", "$1 $2");
            texto = Regex.Replace(texto, @"\s*\n\s*", "\n");
            texto = texto.Trim();
            if (texto.Length > 0 && char.IsLetter(texto[0]))
                texto = char.ToUpper(texto[0]) + texto.Substring(1);
            texto = Regex.Replace(texto, @"([.!?]\s+)([a-záàâãéêíóôõúç])",
                m => m.Groups[1].Value + char.ToUpper(m.Groups[2].Value[0]).ToString());
            texto = Regex.Replace(texto, @"(\n\s*)([a-záàâãéêíóôõúç])",
                m => m.Groups[1].Value + char.ToUpper(m.Groups[2].Value[0]).ToString());
            if (texto.Length > 0 && ".!?…".IndexOf(texto[texto.Length - 1]) < 0)
                texto += ".";
            return texto;
        }

        void ColarNoCursor(string texto)
        {
            string anterior = null;
            try { if (Clipboard.ContainsText()) anterior = Clipboard.GetText(); } catch { }
            Clipboard.SetText(texto);
            Thread.Sleep(30);
            // Control V onde o cursor está, sem tirar o foco do programa da pessoa.
            keybd_event(0x11, 0, 0, UIntPtr.Zero);
            keybd_event(0x56, 0, 0, UIntPtr.Zero);
            keybd_event(0x56, 0, 2, UIntPtr.Zero);
            keybd_event(0x11, 0, 2, UIntPtr.Zero);
            if (anterior != null)
            {
                string copia = anterior;
                Task.Run(async () =>
                {
                    await Task.Delay(800);
                    try { BeginInvoke(new Action(() => { try { Clipboard.SetText(copia); } catch { } })); } catch { }
                });
            }
        }

        void PrepararModelo()
        {
            if (baixando) { Avisar("O modelo já está baixando. Aguarde a porcentagem."); return; }
            if (ModeloPronto()) { Avisar("O modelo do modo " + (modo == 1 ? "Preciso" : "Rápido") + " já está pronto. Pode ditar pelo atalho."); return; }
            baixando = true;
            ultimoPercentual = -1;
            itemModelo.Enabled = false;
            Avisar("Baixando o modelo do modo " + (modo == 1 ? "Preciso, cerca de 190 megabytes" : "Rápido, cerca de 57 megabytes") + ". Não feche o programa, o computador continua livre.");
            string parcial = caminhoModelo + ".parcial";
            var cliente = new WebClient();
            cliente.DownloadProgressChanged += (s, e) =>
            {
                int pct = e.TotalBytesToReceive > 0
                    ? (int)(e.BytesReceived * 100 / e.TotalBytesToReceive)
                    : (int)(e.BytesReceived * 100 / TamanhosModelo[modo]);
                if (pct >= ultimoPercentual + 10)
                {
                    ultimoPercentual = pct;
                    Avisar("Baixando o modelo de voz: " + pct + " por cento.");
                }
            };
            cliente.DownloadFileCompleted += (s, e) =>
            {
                baixando = false;
                itemModelo.Enabled = true;
                if (e.Error != null)
                {
                    Avisar("O download falhou: " + e.Error.Message + " Confira a internet e no menu Opções, aperte Preparar modelo de voz de novo.");
                    return;
                }
                try
                {
                    if (File.Exists(caminhoModelo)) File.Delete(caminhoModelo);
                    File.Move(parcial, caminhoModelo);
                    if (!ModeloPronto()) throw new Exception("arquivo baixado incompleto");
                    Avisar("Modelo pronto! Aperte " + NomesAtalho[atalhoIndice] + " em qualquer programa, fale, e aperte de novo para o texto aparecer.");
                }
                catch (Exception ex)
                {
                    Avisar("Não consegui guardar o modelo: " + ex.Message + " No menu Opções, aperte Preparar modelo de voz de novo.");
                }
            };
            try { cliente.DownloadFileAsync(new Uri(UrlsModelo[modo]), parcial); }
            catch (Exception ex)
            {
                baixando = false;
                itemModelo.Enabled = true;
                Avisar("Não consegui começar o download: " + ex.Message);
            }
        }

        void AplicarIniciarWindows()
        {
            try
            {
                using (var chave = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"))
                {
                    if (iniciarWindows)
                        chave.SetValue("DitadoAcessivel", "\"" + Application.ExecutablePath + "\"");
                    else
                        chave.DeleteValue("DitadoAcessivel", false);
                }
            }
            catch { }
        }

        void SalvarConfig()
        {
            try
            {
                File.WriteAllLines(caminhoConfig, new[]
                {
                    "versao=15",
                    "atalho=" + atalhoIndice,
                    "modo=" + modo,
                    "colar=" + (colarTexto ? "1" : "0"),
                    "avisos=" + (avisos ? "1" : "0"),
                    "iniciar=" + (iniciarWindows ? "1" : "0")
                });
            }
            catch { }
        }

        void CarregarConfig()
        {
            try
            {
                if (!File.Exists(caminhoConfig)) return;
                string[] linhas = File.ReadAllLines(caminhoConfig);
                bool configNova = Array.IndexOf(linhas, "versao=14") >= 0 || Array.IndexOf(linhas, "versao=15") >= 0;
                foreach (string linha in linhas)
                {
                    string[] partes = linha.Split('=');
                    if (partes.Length != 2) continue;
                    if (partes[0] == "atalho")
                    {
                        int i;
                        if (int.TryParse(partes[1], out i) && i >= 0 && i < NomesAtalho.Length)
                            atalhoIndice = i;
                    }
                    else if (partes[0] == "modo")
                    {
                        int i;
                        // Config antiga (antes da 1.4) volta ao modo Rápido,
                        // que é o que traz o texto logo para a caixa.
                        if (configNova && int.TryParse(partes[1], out i) && i >= 0 && i < NomesModo.Length)
                        { modo = i; }
                    }
                    else if (partes[0] == "colar") colarTexto = partes[1] == "1";
                    else if (partes[0] == "avisos") avisos = partes[1] == "1";
                    else if (partes[0] == "iniciar") iniciarWindows = partes[1] == "1";
                }
            }
            catch { }
        }
    }

    // Gravação simples pelo winmm: 16 mil hertz, mono, 16 bits, que é o
    // formato que o Whisper entende. Sem biblioteca externa.
    public class Gravador
    {
        [StructLayout(LayoutKind.Sequential)]
        struct WaveFormat
        {
            public ushort wFormatTag, nChannels;
            public uint nSamplesPerSec, nAvgBytesPerSec;
            public ushort nBlockAlign, wBitsPerSample, cbSize;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct WaveHdr
        {
            public IntPtr lpData;
            public uint dwBufferLength, dwBytesRecorded;
            public IntPtr dwUser;
            public uint dwFlags, dwLoops;
            public IntPtr lpNext, reserved;
        }
        delegate void WaveInProc(IntPtr hwi, uint uMsg, IntPtr dwInstance, IntPtr dwParam1, IntPtr dwParam2);

        [DllImport("winmm.dll")] static extern int waveInOpen(out IntPtr hwi, uint uDeviceID, ref WaveFormat fmt, WaveInProc callback, IntPtr instance, uint flags);
        [DllImport("winmm.dll")] static extern int waveInPrepareHeader(IntPtr hwi, ref WaveHdr hdr, uint size);
        [DllImport("winmm.dll")] static extern int waveInAddBuffer(IntPtr hwi, ref WaveHdr hdr, uint size);
        [DllImport("winmm.dll")] static extern int waveInStart(IntPtr hwi);
        [DllImport("winmm.dll")] static extern int waveInStop(IntPtr hwi);
        [DllImport("winmm.dll")] static extern int waveInReset(IntPtr hwi);
        [DllImport("winmm.dll")] static extern int waveInClose(IntPtr hwi);
        [DllImport("winmm.dll")] static extern int waveInUnprepareHeader(IntPtr hwi, ref WaveHdr hdr, uint size);

        const uint WIM_DATA = 0x3C0;
        IntPtr dispositivo;
        WaveInProc callback;
        List<byte> dados = new List<byte>();
        object trava = new object();
        bool ativo;
        WaveHdr[] cabecalhos;
        IntPtr[] buffers;

        public void Iniciar()
        {
            lock (trava) dados.Clear();
            var fmt = new WaveFormat
            {
                wFormatTag = 1, nChannels = 1, nSamplesPerSec = 16000,
                nAvgBytesPerSec = 32000, nBlockAlign = 2, wBitsPerSample = 16, cbSize = 0
            };
            callback = AoReceber;
            int r = waveInOpen(out dispositivo, 0xFFFFFFFF, ref fmt, callback, IntPtr.Zero, 0x00030000);
            if (r != 0) throw new Exception("microfone não abriu, código " + r + ".");
            ativo = true;
            cabecalhos = new WaveHdr[4];
            buffers = new IntPtr[4];
            for (int i = 0; i < 4; i++)
            {
                buffers[i] = Marshal.AllocHGlobal(3200);
                cabecalhos[i] = new WaveHdr { lpData = buffers[i], dwBufferLength = 3200 };
                waveInPrepareHeader(dispositivo, ref cabecalhos[i], (uint)Marshal.SizeOf(typeof(WaveHdr)));
                waveInAddBuffer(dispositivo, ref cabecalhos[i], (uint)Marshal.SizeOf(typeof(WaveHdr)));
            }
            waveInStart(dispositivo);
        }

        void AoReceber(IntPtr hwi, uint msg, IntPtr instancia, IntPtr p1, IntPtr p2)
        {
            if (msg != WIM_DATA || !ativo) return;
            var hdr = (WaveHdr)Marshal.PtrToStructure(p1, typeof(WaveHdr));
            if (hdr.dwBytesRecorded > 0)
            {
                byte[] copia = new byte[hdr.dwBytesRecorded];
                Marshal.Copy(hdr.lpData, copia, 0, copia.Length);
                lock (trava) dados.AddRange(copia);
            }
            if (ativo && cabecalhos != null)
            {
                for (int i = 0; i < cabecalhos.Length; i++)
                    if (cabecalhos[i].lpData == hdr.lpData)
                    { waveInAddBuffer(dispositivo, ref cabecalhos[i], (uint)Marshal.SizeOf(typeof(WaveHdr))); break; }
            }
        }

        public byte[] Parar()
        {
            ativo = false;
            try { waveInStop(dispositivo); waveInReset(dispositivo); } catch { }
            Thread.Sleep(80);
            try
            {
                for (int i = 0; i < 4; i++)
                {
                    waveInUnprepareHeader(dispositivo, ref cabecalhos[i], (uint)Marshal.SizeOf(typeof(WaveHdr)));
                    Marshal.FreeHGlobal(buffers[i]);
                }
                waveInClose(dispositivo);
            }
            catch { }
            byte[] pcm;
            lock (trava) pcm = dados.ToArray();
            return MontarWav(pcm);
        }

        static byte[] MontarWav(byte[] pcm)
        {
            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms))
            {
                w.Write(Encoding.ASCII.GetBytes("RIFF"));
                w.Write(36 + pcm.Length);
                w.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
                w.Write(16); w.Write((ushort)1); w.Write((ushort)1);
                w.Write(16000); w.Write(32000);
                w.Write((ushort)2); w.Write((ushort)16);
                w.Write(Encoding.ASCII.GetBytes("data"));
                w.Write(pcm.Length);
                w.Write(pcm);
                w.Flush();
                return ms.ToArray();
            }
        }
    }
}
