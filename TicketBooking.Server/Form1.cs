using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Xml.Linq;

namespace TicketBooking.Server
{
    public partial class Form1 : Form
    {
        private TcpServer _server;
        public Form1()
        {
            InitializeComponent();
            _server = new TcpServer();
            _server.OnLog += AppendLog;
            _server.OnClientCountChanged += UpdateClientCount;
            btnStop.Enabled = false;

            LoadDefaultsFromConfig();
            FormClosing += Form1_FormClosing;
        }

        private void LoadDefaultsFromConfig()
        {
            try
            {
                string baseDir = AppDomain.CurrentDomain.BaseDirectory;
                string[] candidates =
                {
                    Path.Combine(baseDir, "TicketBooking.Server.exe.config"),
                    Path.Combine(baseDir, AppDomain.CurrentDomain.FriendlyName + ".config")
                };

                string configPath = candidates.FirstOrDefault(File.Exists);
                if (string.IsNullOrWhiteSpace(configPath)) return;

                XDocument doc = XDocument.Load(configPath);
                Dictionary<string, string> settings = doc
                    .Descendants("appSettings")
                    .Elements("add")
                    .Where(e => !string.IsNullOrWhiteSpace((string)e.Attribute("key")))
                    .ToDictionary(
                        e => ((string)e.Attribute("key")).Trim(),
                        e => (string)e.Attribute("value") ?? string.Empty,
                        StringComparer.OrdinalIgnoreCase);

                string val;
                if (settings.TryGetValue("DefaultServerId", out val) && !string.IsNullOrWhiteSpace(val))
                    txtServerId.Text = val.Trim();
                if (settings.TryGetValue("DefaultPort", out val) && !string.IsNullOrWhiteSpace(val))
                    txtPort.Text = val.Trim();
                if (settings.TryGetValue("DefaultPeers", out val) && !string.IsNullOrWhiteSpace(val))
                    txtPeers.Text = val.Trim();
                if (settings.TryGetValue("DefaultSqlConnectionString", out val) && !string.IsNullOrWhiteSpace(val))
                    txtSqlConn.Text = val.Trim();
            }
            catch
            {
            }
        }

        private void btnStart_Click(object sender, EventArgs e)
        {
            int port;
            if (!int.TryParse(txtPort.Text.Trim(), out port) || port < 1 || port > 65535)
            {
                MessageBox.Show("Port không hợp lệ!");
                return;
            }

            try
            {
                string serverId = txtServerId.Text.Trim();
                string peers = txtPeers.Text.Trim();
                string sqlConn = txtSqlConn.Text.Trim();

                _server.Start(serverId, "0.0.0.0", port, peers, sqlConn);
                btnStart.Enabled = false;
                btnStop.Enabled = true;
            }
            catch (Exception ex)
            {
                MessageBox.Show("Không thể khởi động Server: " + ex.Message, "Lỗi khởi động", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void btnStop_Click(object sender, EventArgs e)
        {
            _server.Stop();
            btnStart.Enabled = true;
            btnStop.Enabled = false;
        }

        private void Form1_FormClosing(object sender, FormClosingEventArgs e)
        {
            try
            {
                _server.Stop();
            }
            catch
            {
            }
        }

        private void AppendLog(string text)
        {
            if (IsDisposed || Disposing || !IsHandleCreated) return;
            try
            {
                if (rtbLog.InvokeRequired)
                {
                    rtbLog.BeginInvoke(new Action<string>(AppendLog), text);
                    return;
                }
                if (!rtbLog.IsDisposed)
                {
                    rtbLog.AppendText(text + Environment.NewLine);
                }
            }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        private void UpdateClientCount(int count)
        {
            if (IsDisposed || Disposing || !IsHandleCreated) return;
            try
            {
                if (lblClients.InvokeRequired)
                {
                    lblClients.BeginInvoke(new Action<int>(UpdateClientCount), count);
                    return;
                }
                if (!lblClients.IsDisposed)
                {
                    lblClients.Text = $"Client đang kết nối: {count}";
                }
            }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        private void textBox3_TextChanged(object sender, EventArgs e)
        {

        }

        private void btnShowtimeAdmin_Click(object sender, EventArgs e)
        {
            FrmShowtimeAdmin form = new FrmShowtimeAdmin(txtSqlConn.Text.Trim(), txtServerId.Text.Trim(), txtPort.Text.Trim());
            form.Show();
        }
    }
}
