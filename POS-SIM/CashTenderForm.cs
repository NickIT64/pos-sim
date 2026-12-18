using System.Drawing;
using System.Windows.Forms;
using POS.Shared;

namespace POS_SIM
{
    internal sealed class CashTenderForm : Form
    {
        private readonly decimal _total;
        private readonly TextBox _amountBox;

        public CashTenderForm(decimal total)
        {
            _total = total;
            Text = "POS SIM - Cash Tender";
            Size = new Size(480, 315);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Color.FromArgb(28, 35, 43);

            Controls.Add(new Label
            {
                Text = "ENTER CASH AMOUNT",
                ForeColor = Color.White,
                Font = new Font("Bahnschrift", 18F, FontStyle.Bold),
                Location = new Point(24, 24),
                Size = new Size(420, 36),
                TextAlign = ContentAlignment.MiddleCenter
            });
            Controls.Add(new Label
            {
                Text = $"TOTAL DUE: {Money.Display(_total)}",
                ForeColor = Color.FromArgb(155, 221, 241),
                Font = new Font("Bahnschrift", 13F, FontStyle.Bold),
                Location = new Point(24, 66),
                Size = new Size(420, 30),
                TextAlign = ContentAlignment.MiddleCenter
            });

            _amountBox = new TextBox
            {
                Text = Money.ToWire(total),
                Font = new Font("Consolas", 22F, FontStyle.Bold),
                ForeColor = Color.White,
                BackColor = Color.FromArgb(17, 23, 28),
                TextAlign = HorizontalAlignment.Right,
                Location = new Point(46, 108),
                Size = new Size(388, 44)
            };
            Controls.Add(_amountBox);

            var quickAmounts = new FlowLayoutPanel { Location = new Point(42, 164), Size = new Size(396, 44) };
            foreach (decimal amount in new[] { 5m, 10m, 20m, 50m })
            {
                var button = new Button
                {
                    Text = $"${amount:0}",
                    Width = 87,
                    Height = 36,
                    BackColor = Color.FromArgb(50, 91, 116),
                    ForeColor = Color.White,
                    FlatStyle = FlatStyle.Flat,
                    Font = new Font("Bahnschrift", 10F, FontStyle.Bold)
                };
                button.Click += (_, _) => _amountBox.Text = Money.ToWire(amount);
                quickAmounts.Controls.Add(button);
            }
            Controls.Add(quickAmounts);

            var cancel = new Button { Text = "CANCEL", DialogResult = DialogResult.Cancel, Location = new Point(46, 224), Size = new Size(150, 42), BackColor = Color.FromArgb(125, 64, 58), ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
            var accept = new Button { Text = "ACCEPT CASH", Location = new Point(238, 224), Size = new Size(196, 42), BackColor = Color.FromArgb(41, 145, 86), ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
            accept.Click += AcceptCash;
            Controls.Add(cancel);
            Controls.Add(accept);
            AcceptButton = accept;
            CancelButton = cancel;
        }

        public decimal TenderedAmount { get; private set; }

        private void AcceptCash(object? sender, EventArgs e)
        {
            // Accepts 20.00 and 20,00. decimal.TryParse on a Bosnian PC read "20.00" as 2000.
            if (!Money.TryParseUserInput(_amountBox.Text, out decimal tendered) || tendered < _total)
            {
                MessageBox.Show($"Enter at least {Money.Display(_total)}.", "Insufficient cash", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            TenderedAmount = decimal.Round(tendered, 2);
            DialogResult = DialogResult.OK;
        }
    }
}
