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

        private readonly PosDatabase _db = new();
        private readonly OmegaPaymentHost _omega = new();
        private readonly PaymentStateMachine _machine = new();
        private readonly List<BasketItem> _basket = new();

        private List<ProductRecord> _products = new();
        private ListView _basketView = null!;
        private FlowLayoutPanel _quickItems = null!;
        private Label _display = null!;
        private Label _totalLabel = null!;
        private Label _itemCountLabel = null!;
        private TextBox _scanBox = null!;
        private int _currentBusinessDayId = -1;
        private int _currentShiftId = -1;
        private int _currentCashierId = -1;
        private string _currentCashierName = "UNKNOWN";

        public TerminalForm()
        {
            InitializeComponent();
            SetupTerminal();
            _machine.OnStateChanged += OnStateChanged;
            _omega.TransactionStarted += OnOmegaTransactionStarted;
            RegisterControlServer.Register(this);
            Load += async (_, _) => await StartSessionAsync();
            FormClosed += (_, _) => RegisterControlServer.Unregister(this);
        }

        internal void RebootInPlace()
        {
            if (_machine.CurrentState == TerminalState.Processing) return;
            _basket.Clear();
            _machine.Cancel();
            RefreshBasket();
            _display.ForeColor = Color.FromArgb(119, 233, 173);
            _display.Text = "REGISTER REBOOTED - READY";
            PosLogger.Warn("SESSION", "Register soft reboot completed from Management Console.");
        }

        private void OnOmegaTransactionStarted(string trsId, int trsNum) =>
            PosLogger.Info("OMEGA", $"Started transaction TRS ID: {trsId} | TRS#: {trsNum}");

        private async Task StartSessionAsync()
        {
            _db.Initialize();
            var login = new LoginForm(_db);
            if (login.ShowDialog() != DialogResult.OK)
            {
                Application.Exit();
                return;
            }

            _currentCashierId = login.CashierId;
            _currentCashierName = login.CashierName;
            _currentBusinessDayId = await _db.OpenBusinessDayAsync();
            _currentShiftId = await _db.StartShiftAsync(_currentCashierId, _currentBusinessDayId);
            await ReloadProductsAsync();

            PosLogger.Info("SESSION", $"Session started - Cashier: {_currentCashierName}");
            _display.Text = "READY TO SCAN";
        }

        private async Task ReloadProductsAsync()
        {
            _products = (await _db.GetProductsAsync()).ToList();
            _quickItems.Controls.Clear();
            foreach (var product in _products)
            {
                var button = CreateButton(
                    $"{product.Name}\n{product.Price:C}\nPLU {product.Plu}",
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
            Text = "POS SIM Register";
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
            var menu = CreateButton("MENU", Accent, 105, 42, 10, (_, _) =>
                MessageBox.Show("POS-SIM menu is ready for the next management features.", "Menu", MessageBoxButtons.OK, MessageBoxIcon.Information));
            menu.Location = new Point(10, 12);
            bar.Controls.Add(menu);
            var status = new Label { Text = "* ONLINE   |   REGISTER 01   |   CASHIER SESSION ACTIVE", AutoSize = true, ForeColor = Color.FromArgb(153, 190, 169), Font = new Font("Segoe UI", 9.5F, FontStyle.Bold), Location = new Point(140, 24) };
            bar.Controls.Add(status);
            return bar;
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
                _display.ForeColor = Color.FromArgb(247, 138, 128);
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

            _display.ForeColor = Color.FromArgb(119, 233, 173);
            _display.Text = $"ADDED: {product.Name.ToUpperInvariant()}";
            RefreshBasket();
            PosLogger.Info("TOUCH_ACTIVITY", $"Item added: {product.Name} | PLU: {product.Plu} | Price: {product.Price:C}");
        }

        private void RemoveSelectedOne()
        {
            BasketItem? item = GetSelectedOrLastBasketItem();
            if (item is null) return;
            item.Quantity--;
            if (item.Quantity == 0) _basket.Remove(item);
            RefreshBasket();
        }

        private void RemoveSelectedLine()
        {
            BasketItem? item = GetSelectedOrLastBasketItem();
            if (item is null) return;
            _basket.Remove(item);
            RefreshBasket();
        }

        private BasketItem? GetSelectedOrLastBasketItem()
        {
            if (_basketView.SelectedItems.Count > 0 && _basketView.SelectedItems[0].Tag is BasketItem selected)
                return selected;
            return _basket.LastOrDefault();
        }

        private void ClearSale()
        {
            if (_machine.CurrentState == TerminalState.Processing) return;
            _basket.Clear();
            _machine.Cancel();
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
                line.SubItems.Add(item.Quantity.ToString());
                line.SubItems.Add(item.Product.Price.ToString("C"));
                line.SubItems.Add((item.Product.Price * item.Quantity).ToString("C"));
                _basketView.Items.Add(line);
            }
            _basketView.EndUpdate();
            _totalLabel.Text = BasketTotal.ToString("C");
            _itemCountLabel.Text = $"{_basket.Sum(item => item.Quantity)} item(s)";
        }

        private void StartTotal()
        {
            if (_basket.Count == 0)
            {
                _display.ForeColor = Color.FromArgb(247, 138, 128);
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
            _machine.ReadCard(method);
            if (!_machine.Process()) return;
            await ProcessOmegaSaleAsync(method, "SALE");
        }

        private async Task TakeCashAsync()
        {
            if (_machine.CurrentState != TerminalState.AmountEntered)
            {
                ShowTotalRequired();
                return;
            }

            using var tenderDialog = new CashTenderForm(BasketTotal);
            if (tenderDialog.ShowDialog(this) != DialogResult.OK) return;
            if (!_machine.BeginCashPayment()) return;
            await ProcessOmegaSaleAsync("CASH", "CASH", tenderDialog.TenderedAmount);
        }

        private void ShowTotalRequired()
        {
            _display.ForeColor = Color.FromArgb(247, 138, 128);
            _display.Text = "PRESS TOTAL BEFORE PAYMENT";
        }

        private async Task ProcessOmegaSaleAsync(string method, string transactionType, decimal cashTendered = 0m)
        {
            try
            {
                var result = await _omega.ProcessSaleAsync(new OmegaTransactionRequest
                {
                    Amount = BasketTotal,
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
                PosLogger.Info("OMEGA", $"Host result TRS#: {result.TrsNum} | Approved: {result.Approved} | Code: {result.HostResponseCode} | Auth: {result.HostAuthCode} | Reason: {result.ResponseReason}");
                _machine.CompleteHostResult(result.Approved, result.ResponseReason, result.ReceiptText);
            }
            catch (Exception ex)
            {
                PosLogger.Error("OMEGA", $"Omega processing failed: {ex.Message}");
                _machine.CompleteHostResult(false, "Omega processing failed", "DECLINED\nOMEGA PROCESSING FAILED");
            }
        }

        private async void OnStateChanged(TerminalState state, string message)
        {
            _display.Text = message.Replace("\r", " ").Replace("\n", " | ");
            PosLogger.Info("PAYMENT_PROCESSOR", $"State changed to: {state} | Display: {_display.Text}");
            switch (state)
            {
                case TerminalState.AmountEntered:
                    _display.ForeColor = Color.FromArgb(255, 211, 105);
                    _display.Text = $"TOTAL {BasketTotal:C} - SELECT PAYMENT";
                    break;
                case TerminalState.Processing:
                    _display.ForeColor = Color.FromArgb(255, 211, 105);
                    break;
                case TerminalState.Approved:
                    _display.ForeColor = Color.FromArgb(119, 233, 173);
                    decimal approvedAmount = _machine.Amount;
                    string approvedTender = _machine.CardMethod;
                    var approvedItems = BuildTransactionItems();
                    await _db.RecordTransactionWithItemsAsync(_currentShiftId, approvedAmount, approvedTender, "APPROVED", approvedItems);
                    PosLogger.Info("PAYMENT_PROCESSOR", $"Transaction APPROVED - Amount: {approvedAmount:C}");
                    _basket.Clear();
                    RefreshBasket();
                    break;
                case TerminalState.Declined:
                    _display.ForeColor = Color.FromArgb(247, 138, 128);
                    PosLogger.Warn("PAYMENT_PROCESSOR", $"Transaction DECLINED - Amount: {_machine.Amount:C}");
                    break;
                default:
                    _display.ForeColor = Color.FromArgb(119, 233, 173);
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
