using System;
using System.Drawing;
using System.Net.Sockets;
using System.Text;
using System.Windows.Forms;
using POS.Shared;

namespace POS.Management
{
    public partial class ManagementForm : Form
    {
        private TcpClient? _client;
        private StreamReader? _reader;
        private StreamWriter? _writer;
        private readonly SemaphoreSlim _commandLock = new(1, 1);
        private bool _connected;
        private readonly PosDatabase _db = new();
        private DataGridView _productsGrid = null!;
        private TextBox _pluBox = null!;
        private TextBox _nameBox = null!;
        private TextBox _priceBox = null!;
        private TextBox _departmentBox = null!;
        private CheckBox _activeBox = null!;
        private int _selectedProductId;

        public ManagementForm()
        {
            InitializeComponent();
            PosLogger.Source = "MANAGEMENT";
            PosLogger.Info("POS Management Console starting up...");
            _db.Initialize();
            SetupUI();
            Shown += async (_, _) => await LoadProductsAsync();
        }

        private void SetupUI()
        {
            this.Text = "POS Management Console";
            this.MinimumSize = new Size(860, 700);
            this.Size = new Size(980, 760);
            this.BackColor = Color.FromArgb(20, 20, 20);
            this.StartPosition = FormStartPosition.CenterScreen;

            // Title
            var title = new Label();
            title.Text = "POS MANAGEMENT CONSOLE";
            title.Font = new Font("Courier New", 14, FontStyle.Bold);
            title.ForeColor = Color.Cyan;
            title.Size = new Size(920, 40);
            title.Location = new Point(20, 15);
            title.TextAlign = ContentAlignment.MiddleCenter;
            this.Controls.Add(title);

            // Status label
            var lblStatus = new Label();
            lblStatus.Name = "lblStatus";
            lblStatus.Text = "● DISCONNECTED";
            lblStatus.Font = new Font("Segoe UI", 10, FontStyle.Bold);
            lblStatus.ForeColor = Color.Red;
            lblStatus.Size = new Size(920, 25);
            lblStatus.Location = new Point(20, 55);
            lblStatus.TextAlign = ContentAlignment.MiddleCenter;
            this.Controls.Add(lblStatus);

            // Connect button
            var btnConnect = new Button();
            btnConnect.Text = "CONNECT TO REGISTER";
            btnConnect.Font = new Font("Segoe UI", 10, FontStyle.Bold);
            btnConnect.ForeColor = Color.White;
            btnConnect.BackColor = Color.FromArgb(30, 100, 180);
            btnConnect.FlatStyle = FlatStyle.Flat;
            btnConnect.Size = new Size(200, 40);
            btnConnect.Location = new Point(360, 88);
            btnConnect.Name = "btnConnect";
            btnConnect.Click += async (s, e) => await ConnectAsync(btnConnect);
            this.Controls.Add(btnConnect);

            // Log box
            var log = new RichTextBox();
            log.Name = "rtbLog";
            log.Font = new Font("Courier New", 9);
            log.ForeColor = Color.LimeGreen;
            log.BackColor = Color.Black;
            log.Size = new Size(920, 180);
            log.Location = new Point(20, 140);
            log.ReadOnly = true;
            this.Controls.Add(log);

            // Command buttons
            AddCmdButton("PING", Color.FromArgb(30, 100, 180), new Point(75, 340), "PING");
            AddCmdButton("STATUS", Color.FromArgb(30, 100, 180), new Point(185, 340), "STATUS");
            AddCmdButton("REBOOT", Color.FromArgb(180, 120, 0), new Point(295, 340), "REBOOT");
            AddCmdButton("RUN SIM", Color.FromArgb(103, 79, 156), new Point(405, 340), "RUN_ANOTHER_SIM");
            AddCmdButton("SEND SAF", Color.FromArgb(40, 120, 110), new Point(515, 340), "FORWARD_SAF");
            AddCmdButton("CLOSE BATCH", Color.FromArgb(150, 60, 60), new Point(625, 340), "CLOSE_BATCH");

            // Custom command
            var txtCmd = new TextBox();
            txtCmd.Name = "txtCmd";
            txtCmd.Font = new Font("Courier New", 11);
            txtCmd.ForeColor = Color.White;
            txtCmd.BackColor = Color.FromArgb(40, 40, 40);
            txtCmd.Size = new Size(800, 35);
            txtCmd.Location = new Point(20, 410);
            txtCmd.PlaceholderText = "Custom command...";
            this.Controls.Add(txtCmd);

            var btnSend = new Button();
            btnSend.Text = "SEND";
            btnSend.Font = new Font("Segoe UI", 10, FontStyle.Bold);
            btnSend.ForeColor = Color.White;
            btnSend.BackColor = Color.FromArgb(60, 140, 60);
            btnSend.FlatStyle = FlatStyle.Flat;
            btnSend.Size = new Size(100, 35);
            btnSend.Location = new Point(830, 410);
            btnSend.Click += async (s, e) => await SendCommandAsync(txtCmd.Text);
            this.Controls.Add(btnSend);

            var rateLabel = new Label
            {
                Text = "ZP200 APPROVAL RATE",
                ForeColor = Color.LightGray,
                Font = new Font("Segoe UI", 9, FontStyle.Bold),
                Location = new Point(610, 88),
                Size = new Size(170, 25),
                TextAlign = ContentAlignment.MiddleRight
            };
            Controls.Add(rateLabel);
            var rateInput = new NumericUpDown
            {
                Minimum = 0,
                Maximum = 100,
                Value = 50,
                Location = new Point(790, 90),
                Size = new Size(65, 25),
                BackColor = Color.FromArgb(45, 45, 45),
                ForeColor = Color.White
            };
            Controls.Add(rateInput);
            var setRate = new Button
            {
                Text = "SET %",
                Location = new Point(862, 88),
                Size = new Size(78, 28),
                BackColor = Color.FromArgb(58, 116, 151),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat
            };
            setRate.Click += async (_, _) => await SetZpApprovalRateAsync((int)rateInput.Value);
            Controls.Add(setRate);

            BuildProductManager();
        }

        private void BuildProductManager()
        {
            var section = new GroupBox
            {
                Text = "PRODUCT CATALOG - refreshes live on a connected register",
                ForeColor = Color.Cyan,
                Font = new Font("Segoe UI", 10, FontStyle.Bold),
                BackColor = Color.FromArgb(20, 20, 20),
                Location = new Point(20, 465),
                Size = new Size(920, 245)
            };
            Controls.Add(section);

            _productsGrid = new DataGridView
            {
                Location = new Point(12, 28),
                Size = new Size(530, 200),
                ReadOnly = true,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                MultiSelect = false,
                BackgroundColor = Color.Black,
                GridColor = Color.FromArgb(70, 70, 70),
                ForeColor = Color.White,
                RowHeadersVisible = false,
                EnableHeadersVisualStyles = false,
                DefaultCellStyle = new DataGridViewCellStyle
                {
                    BackColor = Color.FromArgb(28, 34, 40),
                    ForeColor = Color.White,
                    SelectionBackColor = Color.FromArgb(0, 119, 190),
                    SelectionForeColor = Color.White
                },
                AlternatingRowsDefaultCellStyle = new DataGridViewCellStyle
                {
                    BackColor = Color.FromArgb(38, 46, 54),
                    ForeColor = Color.White,
                    SelectionBackColor = Color.FromArgb(0, 119, 190),
                    SelectionForeColor = Color.White
                },
                ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle
                {
                    BackColor = Color.FromArgb(52, 65, 76),
                    ForeColor = Color.White,
                    Font = new Font("Segoe UI", 9, FontStyle.Bold),
                    Alignment = DataGridViewContentAlignment.MiddleLeft
                }
            };
            _productsGrid.SelectionChanged += ProductSelectionChanged;
            section.Controls.Add(_productsGrid);

            section.Controls.Add(CreateFieldLabel("PLU", new Point(560, 28)));
            _pluBox = CreateFieldBox(new Point(640, 25));
            section.Controls.Add(_pluBox);
            section.Controls.Add(CreateFieldLabel("NAME", new Point(560, 68)));
            _nameBox = CreateFieldBox(new Point(640, 65));
            section.Controls.Add(_nameBox);
            section.Controls.Add(CreateFieldLabel("PRICE", new Point(560, 108)));
            _priceBox = CreateFieldBox(new Point(640, 105));
            section.Controls.Add(_priceBox);
            section.Controls.Add(CreateFieldLabel("DEPT", new Point(560, 148)));
            _departmentBox = CreateFieldBox(new Point(640, 145));
            section.Controls.Add(_departmentBox);
            _activeBox = new CheckBox { Text = "ACTIVE", Checked = true, ForeColor = Color.White, Location = new Point(560, 185), AutoSize = true };
            section.Controls.Add(_activeBox);

            var newButton = new Button { Text = "NEW ITEM", Location = new Point(650, 180), Size = new Size(100, 32), BackColor = Color.FromArgb(50, 90, 120), ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
            newButton.Click += (_, _) => ClearProductEditor();
            section.Controls.Add(newButton);
            var saveButton = new Button { Text = "SAVE ITEM", Location = new Point(760, 180), Size = new Size(130, 32), BackColor = Color.FromArgb(60, 140, 60), ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
            saveButton.Click += async (_, _) => await SaveProductAsync();
            section.Controls.Add(saveButton);
        }

        private static Label CreateFieldLabel(string text, Point location) => new()
        {
            Text = text,
            ForeColor = Color.LightGray,
            Location = location,
            Size = new Size(75, 26),
            TextAlign = ContentAlignment.MiddleLeft
        };

        private static TextBox CreateFieldBox(Point location) => new()
        {
            Location = location,
            Size = new Size(250, 28),
            BackColor = Color.FromArgb(45, 45, 45),
            ForeColor = Color.White,
            BorderStyle = BorderStyle.FixedSingle
        };

        private async Task LoadProductsAsync()
        {
            _productsGrid.DataSource = (await _db.GetProductsAsync(false)).ToList();
            _productsGrid.Columns[nameof(ProductRecord.Id)].Visible = false;
        }

        private void ProductSelectionChanged(object? sender, EventArgs e)
        {
            if (_productsGrid.CurrentRow?.DataBoundItem is not ProductRecord product) return;
            _selectedProductId = product.Id;
            _pluBox.Text = product.Plu;
            _nameBox.Text = product.Name;
            _priceBox.Text = Money.ToWire(product.Price);
            _departmentBox.Text = product.Department;
            _activeBox.Checked = product.IsActive;
        }

        private void ClearProductEditor()
        {
            _selectedProductId = 0;
            _productsGrid.ClearSelection();
            _pluBox.Clear();
            _nameBox.Clear();
            _priceBox.Clear();
            _departmentBox.Text = "General";
            _activeBox.Checked = true;
            _pluBox.Focus();
        }

        private async Task SaveProductAsync()
        {
            if (string.IsNullOrWhiteSpace(_pluBox.Text) || string.IsNullOrWhiteSpace(_nameBox.Text))
            {
                MessageBox.Show("PLU and product name are required.", "Product details required", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (!Money.TryParseUserInput(_priceBox.Text, out decimal price) || price < 0)
            {
                MessageBox.Show("Enter a valid product price.", "Invalid price", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            try
            {
                await _db.SaveProductAsync(new ProductRecord(
                    _selectedProductId,
                    _pluBox.Text,
                    _nameBox.Text,
                    price,
                    _departmentBox.Text,
                    _activeBox.Checked));
                await LoadProductsAsync();
                Log($"Saved product: {_nameBox.Text} ({_pluBox.Text})");
                if (_connected) await SendCommandAsync("REFRESH_PRODUCTS");
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "Product was not saved", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void AddCmdButton(string label, Color color, Point location, string cmd)
        {
            var btn = new Button();
            btn.Text = label;
            btn.Font = new Font("Segoe UI", 8, FontStyle.Bold);
            btn.ForeColor = Color.White;
            btn.BackColor = color;
            btn.FlatStyle = FlatStyle.Flat;
            btn.Size = new Size(100, 40);
            btn.Location = location;
            btn.Click += async (s, e) => await SendCommandAsync(cmd);
            this.Controls.Add(btn);
        }

        private async Task SetZpApprovalRateAsync(int rate)
        {
            try
            {
                using var client = new TcpClient();
                await client.ConnectAsync("127.0.0.1", PosRegisterControl.Zp200ControlPort);
                await using var stream = client.GetStream();
                using var reader = new StreamReader(stream, leaveOpen: true);
                using var writer = new StreamWriter(stream, leaveOpen: true) { AutoFlush = true };
                await writer.WriteLineAsync($"SET_APPROVAL_RATE {rate}");
                string? response = await reader.ReadLineAsync();
                Log($"ZP200: {response ?? "no response"}");
            }
            catch (Exception ex)
            {
                Log($"ZP200 is not available: {ex.Message}");
            }
        }

        private async Task ConnectAsync(Button connectButton)
        {
            try
            {
                var client = new TcpClient();
                await client.ConnectAsync("127.0.0.1", PosRegisterControl.RegisterControlPort);
                var stream = client.GetStream();
                _client = client;
                _reader = new StreamReader(stream, Encoding.UTF8, leaveOpen: true);
                _writer = new StreamWriter(stream, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };
                _connected = true;

                if (Controls["lblStatus"] is Label lblStatus)
                {
                    lblStatus.Text = "● CONNECTED TO POS SIM REGISTER";
                    lblStatus.ForeColor = Color.LimeGreen;
                }

                connectButton.Enabled = false;
                connectButton.BackColor = Color.FromArgb(50, 50, 50);
                Log($"Connected to live POS SIM Register on port {PosRegisterControl.RegisterControlPort}");
            }
            catch (Exception ex)
            {
                Log($"Connection failed: {ex.Message}");
            }
        }

        /// <summary>
        /// Sends one command and waits for one reply line. Used to be a blocking read of whatever bytes
        /// showed up, on the UI thread, so a slow batch close froze the console and long replies got cut.
        /// </summary>
        private async Task SendCommandAsync(string cmd)
        {
            if (!_connected || _writer is null || _reader is null) { Log("No POS SIM Register is connected."); return; }
            if (string.IsNullOrWhiteSpace(cmd)) return;

            await _commandLock.WaitAsync();
            try
            {
                string command = cmd.Trim().ToUpperInvariant();
                await _writer.WriteLineAsync(command);
                Log($">> SENT: {command}");
                PosLogger.Info($"Command sent to POS SIM Register: {command}");

                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                string? response = await _reader.ReadLineAsync(timeout.Token);
                if (response is null) throw new IOException("Register closed the connection.");

                // Multi-lane replies come back as one line split with " ; ". One line per lane reads better.
                foreach (string part in response.Split(" ; "))
                {
                    Log($"<< RECV: {part}");
                }
            }
            catch (Exception ex)
            {
                Log($"Error: {ex.Message}");
                MarkDisconnected();
            }
            finally
            {
                _commandLock.Release();
            }
        }

        private void MarkDisconnected()
        {
            _connected = false;
            _reader?.Dispose();
            _writer?.Dispose();
            _client?.Dispose();
            _reader = null;
            _writer = null;
            _client = null;
            if (Controls["lblStatus"] is Label lblStatus)
            {
                lblStatus.Text = "● DISCONNECTED";
                lblStatus.ForeColor = Color.Red;
            }
            if (Controls["btnConnect"] is Button connectButton)
            {
                connectButton.Enabled = true;
                connectButton.BackColor = Color.FromArgb(30, 100, 180);
            }
        }


        private void Log(string message)
        {
            if (Controls["rtbLog"] is not RichTextBox log) return;
            log.AppendText($"[{DateTime.Now:HH:mm:ss}] {message}\n");
            log.ScrollToCaret();
        }
    }
}
