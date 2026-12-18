using System.Drawing;
using System.Windows.Forms;
using Omega;
using POS.Shared;

namespace POS_SIM
{
    public partial class TerminalForm : Form
    {
        private static readonly Color Shell = Color.FromArgb(28, 35, 43);
        private static readonly Color Panel = Color.FromArgb(39, 49, 59);
        private static readonly Color PanelAlt = Color.FromArgb(48, 61, 72);
        private static readonly Color Accent = Color.FromArgb(18, 139, 178);
        private static readonly Color Success = Color.FromArgb(40, 151, 91);
        private static readonly Color Danger = Color.FromArgb(184, 67, 62);

        private static readonly Color Warning = Color.FromArgb(255, 211, 105);
        private static readonly Color Good = Color.FromArgb(119, 233, 173);
        private static readonly Color Bad = Color.FromArgb(247, 138, 128);

        private readonly PosDatabase _db = new();
        private readonly OmegaPaymentHost _omega;
        private readonly PaymentStateMachine _machine = new();
        private readonly List<BasketItem> _basket = new();

        private List<ProductRecord> _products = new();
        private ListView _basketView = null!;
        private FlowLayoutPanel _quickItems = null!;
        private Label _display = null!;
        private Label _totalLabel = null!;
        private Label _itemCountLabel = null!;
        private TextBox _scanBox = null!;
        private Label _statusLabel = null!;
        private int _currentBusinessDayId = -1;
        private int _currentShiftId = -1;
        private int _currentCashierId = -1;
        private string _currentCashierName = "UNKNOWN";

        public TerminalForm(int laneNumber = 1)
        {
            LaneNumber = laneNumber;
            TerminalId = $"TERM-{laneNumber:000}";
            _omega = new OmegaPaymentHost(new OmegaOptions { TerminalId = TerminalId });

            InitializeComponent();
            SetupTerminal();
            _machine.OnStateChanged += OnStateChanged;
            _omega.TransactionStarted += OnOmegaTransactionStarted;
            Load += async (_, _) => await StartSessionAsync();
            FormClosed += (_, _) => EndSession();
        }

        public int LaneNumber { get; }

        public string TerminalId { get; }

        internal void RebootInPlace()
        {
            if (_machine.IsBusy) return;
            _basket.Clear();
            if (_machine.CurrentState != TerminalState.Idle) _machine.Cancel();
            RefreshBasket();
            _display.ForeColor = Good;
            _display.Text = "REGISTER REBOOTED - READY";
            PosLogger.Warn("SESSION", $"{TerminalId} soft reboot completed from Management Console.");
        }

        internal string StatusLine()
        {
            var batch = _omega.CurrentBatch;
            return $"{TerminalId}|STATE:{_machine.CurrentState}|BATCH:{batch.BatchId}|CARD:{batch.CardCount}/{Money.ToWire(batch.CardTotal)}|SAF:{_omega.PendingSafCount}";
        }

        internal async Task<string> CloseBatchAsync()
        {
            if (_machine.CurrentState != TerminalState.Idle || _basket.Count > 0)
            {
                return $"{TerminalId}:BUSY_FINISH_THE_SALE_FIRST";
            }

            var result = await _omega.CloseBatchAsync();
            PosLogger.Info("BATCH", result.ToReport().Replace("\n", " | "));
            UpdateStatusBar();
            return result.Closed
                ? $"{TerminalId}:BATCH_CLOSED:{result.BatchId}|CARD:{result.CardCount}/{Money.ToWire(result.CardTotal)}|CASH:{result.CashCount}/{Money.ToWire(result.CashTotal)}|NEXT:{result.NextBatchId}"
                : $"{TerminalId}:BATCH_NOT_CLOSED:{result.BatchId}|RC:{result.ResponseCode}|{result.Message}";
        }

        internal async Task<string> ForwardSafAsync()
        {
            int sent = await _omega.ForwardSafAsync();
            UpdateStatusBar();
            return $"{TerminalId}:SAF_FORWARDED:{sent}|PENDING:{_omega.PendingSafCount}";
        }

        private void OnOmegaTransactionStarted(string trsId, int trsNum) =>
            PosLogger.Info("OMEGA", $"Started transaction TRS ID: {trsId} | TRS#: {trsNum}");

        private async Task StartSessionAsync()
        {
            try
            {
                _db.Initialize();
                using var login = new LoginForm(_db);
                if (login.ShowDialog(this) != DialogResult.OK)
                {
                    // Used to be Application.Exit(), which killed every lane, not just this one.
                    Close();
                    return;
                }

                _currentCashierId = login.CashierId;
                _currentCashierName = login.CashierName;

                // One business day stays open until someone closes it. The old code opened a new one on every launch.
                _currentBusinessDayId = await _db.GetOrOpenBusinessDayAsync();
                _currentShiftId = await _db.StartShiftAsync(_currentCashierId, _currentBusinessDayId);
                await ReloadProductsAsync();

                PosLogger.Info("SESSION", $"Session started - {TerminalId} - Cashier: {_currentCashierName}");
                _display.Text = "READY TO SCAN";
                UpdateStatusBar();

                if (_omega.PendingSafCount > 0)
                {
                    _ = ForwardSafQuietlyAsync();
                }
            }
            catch (Exception ex)
            {
                PosLogger.Error("SESSION", $"Register failed to start: {ex.Message}");
                MessageBox.Show(this, $"The register couldn't start.\n\n{ex.Message}", "POS SIM", MessageBoxButtons.OK, MessageBoxIcon.Error);
                Close();
            }
        }

        private void EndSession()
        {
            RegisterControlServer.Unregister(this);
            if (_currentShiftId <= 0) return;

            try
            {
                // Shifts used to stay ACTIVE forever. Close it on the way out.
                // Task.Run so the UI thread never waits on its own continuation.
                int shiftId = _currentShiftId;
                Task.Run(() => _db.EndShiftAsync(shiftId)).Wait(TimeSpan.FromSeconds(3));
                PosLogger.Info("SESSION", $"Shift {shiftId} ended on {TerminalId}");
            }
            catch (Exception ex)
            {
                PosLogger.Warn("SESSION", $"Could not end shift {_currentShiftId}: {ex.GetBaseException().Message}");
            }
        }

        private async Task ForwardSafQuietlyAsync()
        {
            try
            {
                int sent = await _omega.ForwardSafAsync();
                if (sent > 0) PosLogger.Info("SAF", $"{TerminalId} sent {sent} stored offline sale(s) to the host");
            }
            catch (Exception ex)
            {
                PosLogger.Warn("SAF", $"SAF forward failed: {ex.Message}");
            }

            UpdateStatusBar();
        }

        private async Task ReloadProductsAsync()
        {
            _products = (await _db.GetProductsAsync()).ToList();
            _quickItems.Controls.Clear();
            foreach (var product in _products)
            {
                var button = CreateButton(
                    $"{product.Name}\n{Money.Display(product.Price)}\nPLU {product.Plu}",
                    Accent,
                    172,
                    94,
                    10);
                button.Tag = product;
                button.TextAlign = ContentAlignment.MiddleLeft;
                button.Padding = new Padding(12, 0, 6, 0);
                button.Click += (_, _) => AddProduct((ProductRecord)button.Tag);
                _quickItems.Controls.Add(button);
            }
        }

        internal void RefreshProductCatalog()
        {
            _ = ReloadProductsAsync();
        }

        private void SetupTerminal()
        {
            PosLogger.Source = "TERMINAL";
            PosLogger.Info("GENERAL", "POS Terminal starting up...");
            Text = $"POS SIM Register {LaneNumber:00} ({TerminalId})";
            MinimumSize = new Size(1180, 760);
            Size = new Size(1400, 900);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Shell;
            Font = new Font("Segoe UI", 10F);

            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                BackColor = Shell,
                ColumnCount = 1,
                RowCount = 3,
                Padding = new Padding(14)
            };
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 72));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 66));
            Controls.Add(root);

            root.Controls.Add(BuildHeader(), 0, 0);
            root.Controls.Add(BuildCheckoutArea(), 0, 1);
            root.Controls.Add(BuildTaskbar(), 0, 2);
        }

        private Control BuildHeader()
        {
            var header = new Panel { Dock = DockStyle.Fill, BackColor = Panel };
            var brand = new Label
            {
                Text = "POS SIM",
                Font = new Font("Bahnschrift", 22F, FontStyle.Bold),
                ForeColor = Color.White,
                AutoSize = true,
                Location = new Point(20, 16)
            };
            header.Controls.Add(brand);

            _display = new Label
            {
                Text = "STARTING...",
                Font = new Font("Bahnschrift", 13F, FontStyle.Bold),
                ForeColor = Color.FromArgb(119, 233, 173),
                TextAlign = ContentAlignment.MiddleRight,
                Dock = DockStyle.Right,
                Width = 490,
                Padding = new Padding(0, 0, 22, 0)
            };
            header.Controls.Add(_display);
            return header;
        }

        private Control BuildCheckoutArea()
        {
            var area = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Padding = new Padding(0, 14, 0, 14) };
            area.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 61));
            area.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 39));
            area.Controls.Add(BuildBasketPanel(), 0, 0);
            area.Controls.Add(BuildActionPanel(), 1, 0);
            return area;
        }

        private Control BuildBasketPanel()
        {
            var panel = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                BackColor = Panel,
                Margin = new Padding(0, 0, 10, 0),
                Padding = new Padding(16),
                ColumnCount = 1,
                RowCount = 4
            };
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
            panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 58));
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 86));

            var title = new Label { Text = "CURRENT SALE", Font = new Font("Bahnschrift", 16F, FontStyle.Bold), ForeColor = Color.White, Dock = DockStyle.Fill };
            panel.Controls.Add(title, 0, 0);

            _basketView = new ListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                FullRowSelect = true,
                MultiSelect = false,
                HideSelection = false,
                AllowColumnReorder = false,
                GridLines = false,
                HeaderStyle = ColumnHeaderStyle.Nonclickable,
                BackColor = Color.FromArgb(23, 29, 35),
                ForeColor = Color.White,
                Font = new Font("Segoe UI", 11F),
                BorderStyle = BorderStyle.None
            };
            _basketView.Columns.Add("ITEM", 260);
            _basketView.Columns.Add("PLU", 90);
            _basketView.Columns.Add("QTY", 56, HorizontalAlignment.Center);
            _basketView.Columns.Add("PRICE", 90, HorizontalAlignment.Right);
            _basketView.Columns.Add("TOTAL", 100, HorizontalAlignment.Right);
            _basketView.ColumnWidthChanging += (_, e) =>
            {
                e.NewWidth = _basketView.Columns[e.ColumnIndex].Width;
                e.Cancel = true;
            };

            var controls = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.LeftToRight, Padding = new Padding(0, 10, 0, 0) };
            controls.Controls.Add(CreateButton("REMOVE ONE", PanelAlt, 128, 38, 9, (_, _) => RemoveSelectedOne()));
            controls.Controls.Add(CreateButton("VOID ITEM", Danger, 112, 38, 9, (_, _) => RemoveSelectedLine()));
            controls.Controls.Add(CreateButton("CLEAR SALE", Color.FromArgb(113, 79, 42), 118, 38, 9, (_, _) => ClearSale()));
            _itemCountLabel = new Label { AutoSize = true, ForeColor = Color.FromArgb(176, 190, 197), Font = new Font("Segoe UI", 10F, FontStyle.Bold), Padding = new Padding(18, 9, 0, 0) };
            controls.Controls.Add(_itemCountLabel);

            var totalPanel = new Panel { Dock = DockStyle.Fill, BackColor = Color.FromArgb(20, 92, 112), Padding = new Padding(16, 12, 16, 12) };
            var totalCaption = new Label { Text = "TOTAL DUE", Dock = DockStyle.Left, Width = 160, ForeColor = Color.FromArgb(199, 232, 240), Font = new Font("Bahnschrift", 14F, FontStyle.Bold), TextAlign = ContentAlignment.MiddleLeft };
            _totalLabel = new Label { Text = "$0.00", Dock = DockStyle.Fill, ForeColor = Color.White, Font = new Font("Bahnschrift", 30F, FontStyle.Bold), TextAlign = ContentAlignment.MiddleRight };
            totalPanel.Controls.Add(_totalLabel);
            totalPanel.Controls.Add(totalCaption);

            panel.Controls.Add(_basketView, 0, 1);
            panel.Controls.Add(controls, 0, 2);
            panel.Controls.Add(totalPanel, 0, 3);
            return panel;
        }

        private Control BuildActionPanel()
        {
            var panel = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                BackColor = Panel,
                Padding = new Padding(16),
                ColumnCount = 1,
                RowCount = 5
            };
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 43));
            panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 160));

            var scanCaption = new Label { Text = "SCAN ITEM OR ENTER PLU", Dock = DockStyle.Fill, ForeColor = Color.FromArgb(190, 207, 216), Font = new Font("Bahnschrift", 11F, FontStyle.Bold) };
            _scanBox = new TextBox
            {
                Dock = DockStyle.Fill,
                Font = new Font("Consolas", 16F),
                BackColor = Color.FromArgb(18, 24, 29),
                ForeColor = Color.White,
                BorderStyle = BorderStyle.FixedSingle,
                PlaceholderText = "Scan barcode / type PLU then Enter"
            };
            _scanBox.KeyDown += ScanBox_KeyDown;
            panel.Controls.Add(scanCaption, 0, 0);
            panel.Controls.Add(_scanBox, 0, 1);

            var quickCaption = new Label { Text = "QUICK ITEMS", Dock = DockStyle.Fill, Padding = new Padding(0, 15, 0, 0), ForeColor = Color.White, Font = new Font("Bahnschrift", 14F, FontStyle.Bold) };
            _quickItems = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Panel, Padding = new Padding(0, 2, 0, 2) };
            panel.Controls.Add(quickCaption, 0, 2);
            panel.Controls.Add(_quickItems, 0, 3);

            var payments = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2, Padding = new Padding(0, 10, 0, 0) };
            payments.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            payments.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            payments.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
            payments.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
            payments.Controls.Add(CreatePaymentButton("TOTAL", Color.FromArgb(18, 116, 150), (_, _) => StartTotal()), 0, 0);
            payments.Controls.Add(CreatePaymentButton("CASH", Success, async (_, _) => await TakeCashAsync()), 1, 0);
            payments.Controls.Add(CreatePaymentButton("TAP CARD", Color.FromArgb(58, 90, 176), async (_, _) => await TakeCardAsync("TAP")), 0, 1);
            payments.Controls.Add(CreatePaymentButton("INSERT / SWIPE", Color.FromArgb(58, 90, 176), async (_, _) => await TakeCardAsync("INSERT")), 1, 1);
            panel.Controls.Add(payments, 0, 4);
            return panel;
        }

        private Control BuildTaskbar()
        {
            var bar = new Panel { Dock = DockStyle.Fill, BackColor = Color.FromArgb(17, 22, 27) };
            var menu = CreateButton("MENU", Accent, 105, 42, 10);
            menu.Location = new Point(10, 12);
            menu.Click += (_, _) => BuildMenu().Show(menu, new Point(0, -4), ToolStripDropDownDirection.AboveRight);
            bar.Controls.Add(menu);
            _statusLabel = new Label { Text = $"REGISTER {LaneNumber:00}   |   {TerminalId}   |   STARTING", AutoSize = true, ForeColor = Color.FromArgb(153, 190, 169), Font = new Font("Segoe UI", 9.5F, FontStyle.Bold), Location = new Point(140, 24) };
            bar.Controls.Add(_statusLabel);
            return bar;
        }

        private ContextMenuStrip BuildMenu()
        {
            var menu = new ContextMenuStrip { Font = new Font("Segoe UI", 10F) };
            menu.Items.Add("Batch totals", null, (_, _) => ShowBatchTotals());
            menu.Items.Add("Close batch (end of day)", null, async (_, _) => await CloseBatchFromMenuAsync());
            menu.Items.Add($"Send stored offline sales ({_omega.PendingSafCount})", null, async (_, _) => await ForwardSafFromMenuAsync());
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Open Omega log folder", null, (_, _) => OpenLogFolder());
            return menu;
        }

        private void ShowBatchTotals()
        {
            var t = _omega.CurrentBatch;
            MessageBox.Show(this,
                $"Batch {t.BatchId} on {TerminalId}\n\n" +
                $"Card: {t.CardCount} sale(s), {Money.Display(t.CardTotal)} ({t.OfflineCount} approved offline)\n" +
                $"Cash: {t.CashCount} sale(s), {Money.Display(t.CashTotal)}\n\n" +
                $"Stored offline sales waiting for the host: {_omega.PendingSafCount} ({Money.Display(_omega.PendingSafTotal)})",
                "Batch totals", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private async Task CloseBatchFromMenuAsync()
        {
            if (_machine.CurrentState != TerminalState.Idle || _basket.Count > 0)
            {
                MessageBox.Show(this, "Finish or clear the current sale first.", "Close batch", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            try
            {
                _display.ForeColor = Warning;
                _display.Text = "CLOSING BATCH...";
                var result = await _omega.CloseBatchAsync();
                _display.ForeColor = result.Closed ? Good : Bad;
                _display.Text = result.Closed ? $"BATCH {result.BatchId} CLOSED" : "BATCH NOT CLOSED";
                PosLogger.Info("BATCH", result.ToReport().Replace("\n", " | "));
                MessageBox.Show(this, result.ToReport(), "Close batch", MessageBoxButtons.OK,
                    result.Closed ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
            }
            catch (Exception ex)
            {
                PosLogger.Error("BATCH", $"Batch close failed: {ex.Message}");
                MessageBox.Show(this, ex.Message, "Close batch failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }

            UpdateStatusBar();
        }

        private async Task ForwardSafFromMenuAsync()
        {
            int before = _omega.PendingSafCount;
            await ForwardSafQuietlyAsync();
            MessageBox.Show(this, $"Sent {before - _omega.PendingSafCount} of {before}. {_omega.PendingSafCount} still waiting.",
                "Stored offline sales", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private void OpenLogFolder()
        {
            string? folder = Path.GetDirectoryName(_omega.LogPath);
            if (folder is null || !Directory.Exists(folder)) return;
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", folder) { UseShellExecute = true });
        }

        private void UpdateStatusBar()
        {
            if (IsDisposed || _statusLabel is null) return;
            if (InvokeRequired)
            {
                BeginInvoke(UpdateStatusBar);
                return;
            }

            int saf = _omega.PendingSafCount;
            string online = saf > 0 ? $"OFFLINE SALES WAITING: {saf}" : "ONLINE";
            _statusLabel.Text = $"* {online}   |   REGISTER {LaneNumber:00}   |   {TerminalId}   |   BATCH {_omega.CurrentBatch.BatchId}   |   CASHIER {_currentCashierName.ToUpperInvariant()}";
            _statusLabel.ForeColor = saf > 0 ? Warning : Color.FromArgb(153, 190, 169);
        }

        private static Button CreateButton(string text, Color color, int width, int height, float fontSize, EventHandler? handler = null)
        {
            var button = new Button
            {
                Text = text,
                Width = width,
                Height = height,
                BackColor = color,
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                FlatAppearance = { BorderSize = 0 },
                Font = new Font("Bahnschrift", fontSize, FontStyle.Bold),
                Cursor = Cursors.Hand,
                Margin = new Padding(4)
            };
            if (handler is not null) button.Click += handler;
            return button;
        }

        private static Button CreatePaymentButton(string text, Color color, EventHandler handler)
        {
            var button = CreateButton(text, color, 0, 0, 11, handler);
            button.Dock = DockStyle.Fill;
            button.Margin = new Padding(4);
            return button;
        }

        private void ScanBox_KeyDown(object? sender, KeyEventArgs e)
        {
            if (e.KeyCode != Keys.Enter) return;
            AddScannedProduct(_scanBox.Text);
            e.SuppressKeyPress = true;
        }

        private void AddScannedProduct(string plu)
        {
            if (_machine.CurrentState != TerminalState.Idle) return;
            var product = _products.FirstOrDefault(p => string.Equals(p.Plu, plu.Trim(), StringComparison.OrdinalIgnoreCase));
            if (product is null)
            {
                _display.ForeColor = Bad;
                _display.Text = "UNKNOWN PLU - TRY AGAIN";
                return;
            }

            AddProduct(product);
            _scanBox.Clear();
        }

        private void AddProduct(ProductRecord product)
        {
            if (_machine.CurrentState != TerminalState.Idle) return;
            var existing = _basket.FirstOrDefault(item => item.Product.Plu == product.Plu);
            if (existing is null) _basket.Add(new BasketItem(product, 1));
            else existing.Quantity++;

            _display.ForeColor = Good;
            _display.Text = $"ADDED: {product.Name.ToUpperInvariant()}";
            RefreshBasket();
            PosLogger.Info("TOUCH_ACTIVITY", $"Item added: {product.Name} | PLU: {product.Plu} | Price: {Money.ToWire(product.Price)}");
        }

        private void RemoveSelectedOne()
        {
            if (!CanEditBasket()) return;
            BasketItem? item = GetSelectedOrLastBasketItem();
            if (item is null) return;
            item.Quantity--;
            if (item.Quantity == 0) _basket.Remove(item);
            RefreshBasket();
        }

        private void RemoveSelectedLine()
        {
            if (!CanEditBasket()) return;
            BasketItem? item = GetSelectedOrLastBasketItem();
            if (item is null) return;
            _basket.Remove(item);
            RefreshBasket();
        }

        /// <summary>
        /// The basket can only change while the sale is open. If it was already totalled, editing reopens it
        /// so the cashier has to press TOTAL again. Before this you could void items after TOTAL and the
        /// card got charged the old amount.
        /// </summary>
        private bool CanEditBasket()
        {
            if (_machine.CurrentState == TerminalState.AmountEntered)
            {
                _machine.ReopenSale();
            }

            if (_machine.CurrentState != TerminalState.Idle)
            {
                _display.ForeColor = Bad;
                _display.Text = "PAYMENT IN PROGRESS";
                return false;
            }

            return true;
        }

        private BasketItem? GetSelectedOrLastBasketItem()
        {
            if (_basketView.SelectedItems.Count > 0 && _basketView.SelectedItems[0].Tag is BasketItem selected)
                return selected;
            return _basket.LastOrDefault();
        }

        private void ClearSale()
        {
            if (_machine.IsBusy) return;
            _basket.Clear();
            if (_machine.CurrentState != TerminalState.Idle) _machine.Cancel();
            RefreshBasket();
        }

        private decimal BasketTotal => _basket.Sum(item => item.Product.Price * item.Quantity);

        private void RefreshBasket()
        {
            _basketView.BeginUpdate();
            _basketView.Items.Clear();
            foreach (var item in _basket)
            {
                var line = new ListViewItem(item.Product.Name) { Tag = item };
                line.SubItems.Add(item.Product.Plu);
                line.SubItems.Add(item.Quantity.ToString(System.Globalization.CultureInfo.InvariantCulture));
                line.SubItems.Add(Money.Display(item.Product.Price));
                line.SubItems.Add(Money.Display(item.Product.Price * item.Quantity));
                _basketView.Items.Add(line);
            }
            _basketView.EndUpdate();
            _totalLabel.Text = Money.Display(BasketTotal);
            _itemCountLabel.Text = $"{_basket.Sum(item => item.Quantity)} item(s)";
        }

        private void StartTotal()
        {
            if (_basket.Count == 0)
            {
                _display.ForeColor = Bad;
                _display.Text = "ADD AN ITEM FIRST";
                return;
            }
            _machine.EnterAmount(BasketTotal);
        }

        private async Task TakeCardAsync(string method)
        {
            if (_machine.CurrentState != TerminalState.AmountEntered)
            {
                ShowTotalRequired();
                return;
            }

            PosLogger.Info("TOUCH_ACTIVITY", $"Card read method: {method}");
            if (!_machine.ReadCard(method) || !_machine.Process()) return;
            await ProcessOmegaSaleAsync(method, "SALE");
        }

        private async Task TakeCashAsync()
        {
            if (_machine.CurrentState != TerminalState.AmountEntered)
            {
                ShowTotalRequired();
                return;
            }

            using var tenderDialog = new CashTenderForm(_machine.Amount);
            if (tenderDialog.ShowDialog(this) != DialogResult.OK) return;
            if (!_machine.BeginCashPayment()) return;
            await ProcessOmegaSaleAsync("CASH", "CASH", tenderDialog.TenderedAmount);
        }

        private void ShowTotalRequired()
        {
            _display.ForeColor = Bad;
            _display.Text = "PRESS TOTAL BEFORE PAYMENT";
        }

        private async Task ProcessOmegaSaleAsync(string method, string transactionType, decimal cashTendered = 0m)
        {
            // Charge what was totalled, and refuse if the basket changed somehow. Belt and braces with CanEditBasket.
            decimal amount = _machine.Amount;
            if (amount != BasketTotal)
            {
                PosLogger.Error("PAYMENT_PROCESSOR", $"Basket total {Money.ToWire(BasketTotal)} doesn't match totalled amount {Money.ToWire(amount)}. Sale stopped.");
                _machine.CompleteHostResult(false, "Basket changed after total", "DECLINED\nBASKET CHANGED, PRESS TOTAL AGAIN");
                return;
            }

            var items = BuildTransactionItems();

            try
            {
                var result = await _omega.ProcessSaleAsync(new OmegaTransactionRequest
                {
                    Amount = amount,
                    CardMethod = method,
                    TransactionType = transactionType,
                    CashTendered = cashTendered,
                    LineItems = _basket.Select(item => new OmegaLineItem
                    {
                        Plu = item.Product.Plu,
                        Name = item.Product.Name,
                        UnitPrice = item.Product.Price,
                        Quantity = item.Quantity
                    }).ToList()
                });
                PosLogger.Info("OMEGA", $"Host result TRS#: {result.TrsNum} | Approved: {result.Approved} | Offline: {result.ApprovedOffline} | Code: {result.HostResponseCode} | Auth: {result.HostAuthCode} | Reason: {result.ResponseReason}");

                // Declines get recorded too now. Before, only approvals made it into the database.
                await RecordSaleAsync(amount, method, items, result);
                _machine.CompleteHostResult(result.Approved, result.ResponseReason, result.ReceiptText);
            }
            catch (Exception ex)
            {
                PosLogger.Error("OMEGA", $"Omega processing failed: {ex.Message}");
                _machine.CompleteHostResult(false, "Omega processing failed", "DECLINED\nOMEGA PROCESSING FAILED");
            }

            UpdateStatusBar();
        }

        private async Task RecordSaleAsync(decimal amount, string tender, IReadOnlyList<TransactionLineItem> items, OmegaTransactionResult result)
        {
            try
            {
                await _db.RecordSaleAsync(new SaleRecord(
                    _currentShiftId,
                    amount,
                    tender,
                    result.Approved ? DbStatus.Approved : DbStatus.Declined,
                    items,
                    TerminalId,
                    result.TrsNum,
                    result.HostResponseCode,
                    result.HostAuthCode));
            }
            catch (Exception ex)
            {
                // The money side already happened, so don't pretend the sale failed. Just shout in the log.
                PosLogger.Error("DATABASE", $"Sale TRS# {result.TrsNum} went through but wasn't saved: {ex.Message}");
            }
        }

        private void OnStateChanged(TerminalState state, string message)
        {
            if (IsDisposed) return;
            _display.Text = message.Replace("\r", " ").Replace("\n", " | ");
            PosLogger.Info("PAYMENT_PROCESSOR", $"State changed to: {state} | Display: {_display.Text}");
            switch (state)
            {
                case TerminalState.AmountEntered:
                    _display.ForeColor = Warning;
                    _display.Text = $"TOTAL {Money.Display(_machine.Amount)} - SELECT PAYMENT";
                    break;
                case TerminalState.CardRead:
                case TerminalState.Processing:
                    _display.ForeColor = Warning;
                    break;
                case TerminalState.Approved:
                    _display.ForeColor = Good;
                    PosLogger.Info("PAYMENT_PROCESSOR", $"Transaction APPROVED - Amount: {Money.ToWire(_machine.Amount)}");
                    _basket.Clear();
                    RefreshBasket();
                    break;
                case TerminalState.Declined:
                    _display.ForeColor = Bad;
                    PosLogger.Warn("PAYMENT_PROCESSOR", $"Transaction DECLINED - Amount: {Money.ToWire(_machine.Amount)}");
                    break;
                default:
                    _display.ForeColor = Good;
                    break;
            }
        }

        private IReadOnlyList<TransactionLineItem> BuildTransactionItems() => _basket
            .Select(item => new TransactionLineItem(item.Product.Plu, item.Product.Name, item.Product.Price, item.Quantity))
            .ToList();

        private sealed class BasketItem
        {
            public BasketItem(ProductRecord product, int quantity)
            {
                Product = product;
                Quantity = quantity;
            }

            public ProductRecord Product { get; }
            public int Quantity { get; set; }
        }
    }
}
