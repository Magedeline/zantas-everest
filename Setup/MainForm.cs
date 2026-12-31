using System;
using System.Diagnostics;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Lhotse.Setup {
    internal class MainForm : Form {
        private readonly ComboBox folder = new ComboBox { Dock = DockStyle.Fill };
        private readonly Button browse = new Button { Text = "&Browse...", AutoSize = true };
        private readonly Label status = new Label { AutoSize = true, MaximumSize = new Size(590, 0), Margin = new Padding(3, 6, 3, 10) };
        private readonly Button install = new Button { Text = "&Install", AutoSize = true, MinimumSize = new Size(140, 36) };
        private readonly Button uninstall = new Button { Text = "&Remove", AutoSize = true, MinimumSize = new Size(140, 36) };
        private readonly ProgressBar progress = new ProgressBar { Dock = DockStyle.Fill, Height = 14 };
        private readonly TextBox log = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, AccessibleName = "Progress" };
        private bool busy;

        public MainForm() {
            Text = "Lhotse Setup " + Program.EverestVersion;
            Font = new Font("Segoe UI", 9.75f);
            ClientSize = new Size(640, 480);
            MinimumSize = new Size(560, 440);
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.Dpi;

            TableLayoutPanel table = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Padding = new Padding(16) };
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            table.ColumnStyles.Add(new ColumnStyle());
            void Row(Control control, int span = 2) {
                int row = table.RowCount++;
                table.RowStyles.Add(new RowStyle());
                table.Controls.Add(control, 0, row);
                table.SetColumnSpan(control, span);
            }
            table.RowCount = 0;
            Row(new Label { Text = "Lhotse for Celeste 1.5", Font = new Font("Segoe UI Semibold", 16f), AutoSize = true });
            Row(new Label {
                Text = "An unofficial, experimental fork of the Everest mod loader. It is not made or supported by the Everest team. "
                    + "Your original game files are kept, and Remove puts them back.",
                AutoSize = true, MaximumSize = new Size(590, 0), Margin = new Padding(3, 4, 3, 14)
            });
            Row(new Label { Text = "Celeste &folder:", AutoSize = true });
            Row(folder, 1);
            table.Controls.Add(browse, 1, table.RowCount - 1);
            Row(status);
            FlowLayoutPanel buttons = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 0, 0, 8) };
            buttons.Controls.Add(install);
            buttons.Controls.Add(uninstall);
            Row(buttons);
            Row(progress);
            Row(log);
            table.RowStyles[table.RowCount - 1] = new RowStyle(SizeType.Percent, 100);
            LinkLabel site = new LinkLabel { Text = "Website and help", AutoSize = true, Margin = new Padding(3, 8, 3, 0) };
            site.LinkClicked += (s, e) => Process.Start(Program.Site);
            Row(site);
            Controls.Add(table);
            AcceptButton = install;

            browse.Click += (s, e) => {
                using (FolderBrowserDialog dialog = new FolderBrowserDialog { Description = "Choose the folder that has Celeste.exe in it" })
                    if (dialog.ShowDialog(this) == DialogResult.OK)
                        folder.Text = dialog.SelectedPath;
            };
            folder.TextChanged += (s, e) => UpdateState();
            install.Click += async (s, e) => await Run(Installer.Install);
            uninstall.Click += async (s, e) => {
                if (MessageBox.Show(this, "Remove Everest and put the original Celeste back?\n\nYour mods and save files are not touched.", Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) == DialogResult.OK)
                    await Run(Installer.Uninstall);
            };
            FormClosing += (s, e) => {
                if (busy) {
                    e.Cancel = true;
                    MessageBox.Show(this, "Please wait until it is finished. Stopping halfway would leave the game broken.", Text);
                }
            };
            Shown += (s, e) => {
                foreach (string dir in GameFinder.Find())
                    folder.Items.Add(dir);
                if (folder.Items.Count > 0)
                    folder.SelectedIndex = 0;
                UpdateState();
            };
        }

        private void UpdateState() {
            GameState state = GameState.NotCeleste;
            try {
                state = Installer.GetState(folder.Text.Trim());
            } catch (Exception e) when (e is System.IO.IOException || e is UnauthorizedAccessException || e is ArgumentException || e is NotSupportedException) {
                // Half-typed or unreadable path
            }
            switch (state) {
                case GameState.NotCeleste: status.Text = "Choose the folder that has Celeste.exe in it."; break;
                case GameState.OldCeleste: status.Text = "This is Celeste 1.4 or older. Lhotse needs Celeste 1.5. For this version, use the official Everest."; break;
                case GameState.Vanilla15: status.Text = "Celeste 1.5 found. Ready to install."; break;
                case GameState.Modded15: status.Text = "Everest is already installed here. Install updates it."; break;
                case GameState.Broken15: status.Text = "The original game files are missing. Verify the game's files in Steam first."; break;
            }
            install.Text = state == GameState.Modded15 ? "&Update" : "&Install";
            install.Enabled = !busy && (state == GameState.Vanilla15 || state == GameState.Modded15);
            uninstall.Enabled = !busy && state == GameState.Modded15;
        }

        private async Task Run(Action<string, Action<string>> action) {
            string dir = folder.Text.Trim();
            busy = true;
            folder.Enabled = browse.Enabled = false;
            progress.Style = ProgressBarStyle.Marquee;
            log.Clear();
            UpdateState();
            try {
                await Task.Run(() => action(dir, line => BeginInvoke((Action) (() => log.AppendText(line + Environment.NewLine)))));
            } catch (UnauthorizedAccessException e) {
                Fail("Windows does not allow changes in this folder. Right-click the setup program, choose \"Run as administrator\", and try again.\n\n" + e.Message);
            } catch (Exception e) {
                Fail(e.Message);
            } finally {
                busy = false;
                folder.Enabled = browse.Enabled = true;
                progress.Style = ProgressBarStyle.Blocks;
                UpdateState();
            }
        }

        private void Fail(string message) {
            log.AppendText("ERROR: " + message + Environment.NewLine);
            MessageBox.Show(this, message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
