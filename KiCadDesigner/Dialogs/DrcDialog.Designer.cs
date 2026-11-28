namespace KiCadDesigner
{
    partial class DrcDialog
    {
        private System.ComponentModel.IContainer components = null;
        private System.Windows.Forms.ListView   lvResults   = null!;
        private System.Windows.Forms.Button     btnRun      = null!;
        private System.Windows.Forms.Button     btnClose    = null!;
        private System.Windows.Forms.Label      lblTitle    = null!;

        protected override void Dispose(bool disposing)
        {
            if (disposing && components != null) components.Dispose();
            base.Dispose(disposing);
        }

        private void InitializeComponent()
        {
            components = new System.ComponentModel.Container();
            lvResults  = new System.Windows.Forms.ListView();
            btnRun     = new System.Windows.Forms.Button();
            btnClose   = new System.Windows.Forms.Button();
            lblTitle   = new System.Windows.Forms.Label();

            SuspendLayout();

            // Form
            Text            = "DRC — Design Rule Check";
            Size            = new System.Drawing.Size(640, 500);
            MinimumSize     = new System.Drawing.Size(500, 380);
            StartPosition   = System.Windows.Forms.FormStartPosition.CenterParent;
            BackColor       = Theme.BgTertiary;
            ForeColor       = Theme.TextPrimary;
            Font            = Theme.FontNormal;
            FormBorderStyle = System.Windows.Forms.FormBorderStyle.Sizable;

            // lblTitle
            lblTitle.Text      = "🔍  Design Rule Check";
            lblTitle.Font      = Theme.FontHeader;
            lblTitle.ForeColor = Theme.TextPrimary;
            lblTitle.AutoSize  = true;
            lblTitle.Location  = new System.Drawing.Point(16, 14);

            // lvResults
            lvResults.View          = System.Windows.Forms.View.Details;
            lvResults.FullRowSelect = true;
            lvResults.GridLines     = false;
            lvResults.BackColor     = Theme.BgSecondary;
            lvResults.ForeColor     = Theme.TextPrimary;
            lvResults.BorderStyle   = System.Windows.Forms.BorderStyle.None;
            lvResults.Font          = Theme.FontMono;
            lvResults.Location      = new System.Drawing.Point(16, 46);
            lvResults.Anchor        = System.Windows.Forms.AnchorStyles.Top
                                    | System.Windows.Forms.AnchorStyles.Bottom
                                    | System.Windows.Forms.AnchorStyles.Left
                                    | System.Windows.Forms.AnchorStyles.Right;
            lvResults.Size          = new System.Drawing.Size(600, 360);
            lvResults.Columns.Add("심각도", 80);
            lvResults.Columns.Add("항목",   350);
            lvResults.Columns.Add("위치",   90);
            lvResults.Columns.Add("레이어", 70);

            // btnRun
            btnRun.Text        = "DRC 실행";
            btnRun.FlatStyle   = System.Windows.Forms.FlatStyle.Flat;
            btnRun.BackColor   = Theme.AccentMuted;
            btnRun.ForeColor   = Theme.AccentPrimary;
            btnRun.Font        = Theme.FontNormal;
            btnRun.Cursor      = System.Windows.Forms.Cursors.Hand;
            btnRun.Size        = new System.Drawing.Size(100, 32);
            btnRun.Anchor      = System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Right;
            btnRun.Location    = new System.Drawing.Point(516 - 108, 418);
            btnRun.FlatAppearance.BorderColor = Theme.AccentMuted;
            btnRun.Click      += btnRun_Click;

            // btnClose
            btnClose.Text      = "닫기";
            btnClose.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            btnClose.BackColor = Theme.BgHover;
            btnClose.ForeColor = Theme.TextSecondary;
            btnClose.Font      = Theme.FontNormal;
            btnClose.Cursor    = System.Windows.Forms.Cursors.Hand;
            btnClose.Size      = new System.Drawing.Size(90, 32);
            btnClose.Anchor    = System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Right;
            btnClose.Location  = new System.Drawing.Point(516, 418);
            btnClose.FlatAppearance.BorderColor = Theme.BorderDefault;
            btnClose.Click    += btnClose_Click;

            Controls.AddRange(new System.Windows.Forms.Control[] { lblTitle, lvResults, btnRun, btnClose });

            ResumeLayout(false);
        }
    }
}
