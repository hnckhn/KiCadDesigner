using System;
using System.Drawing;
using System.Windows.Forms;

namespace KiCadDesigner.Controls
{
    /// <summary>간단한 텍스트 입력 다이얼로그</summary>
    public class InputDialog : ThemedDialog
    {
        public string InputText => _tb.Text;

        private readonly TextBox _tb;

        public InputDialog(string prompt, string defaultValue = "")
        {
            Text            = "입력";
            Size            = new Size(360, 150);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox     = false;
            MinimizeBox     = false;
            StartPosition   = FormStartPosition.CenterParent;
            BackColor       = Theme.BgSecondary;

            var lbl = new Label
            {
                Text      = prompt,
                ForeColor = Theme.TextPrimary,
                Location  = new Point(12, 14),
                Size      = new Size(330, 20),
                Font      = Theme.FontNormal
            };

            _tb = new TextBox
            {
                Text      = defaultValue,
                Location  = new Point(12, 38),
                Size      = new Size(330, 24),
                BackColor = Theme.BgTertiary,
                ForeColor = Theme.TextPrimary,
                Font      = Theme.FontNormal,
                BorderStyle = BorderStyle.FixedSingle
            };

            var btnOk = new Button
            {
                Text         = "확인",
                DialogResult = DialogResult.OK,
                Location     = new Point(185, 72),
                Size         = new Size(75, 28),
                FlatStyle    = FlatStyle.Flat,
                BackColor    = Theme.AccentPrimary,
                ForeColor    = Color.White,
                Font         = Theme.FontNormal
            };
            btnOk.FlatAppearance.BorderSize = 0;

            var btnCancel = new Button
            {
                Text         = "취소",
                DialogResult = DialogResult.Cancel,
                Location     = new Point(267, 72),
                Size         = new Size(75, 28),
                FlatStyle    = FlatStyle.Flat,
                BackColor    = Theme.BgTertiary,
                ForeColor    = Theme.TextSecondary,
                Font         = Theme.FontNormal
            };
            btnCancel.FlatAppearance.BorderColor = Theme.BorderDefault;

            AcceptButton = btnOk;
            CancelButton = btnCancel;

            Controls.AddRange(new Control[] { lbl, _tb, btnOk, btnCancel });

            Shown += (_, _) => { _tb.SelectAll(); _tb.Focus(); };
        }
    }
}
