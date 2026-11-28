namespace KiCadDesigner
{
    partial class GerberDialog
    {
        private System.ComponentModel.IContainer components = null;
        private System.Windows.Forms.Label      lblTitle       = null!;
        private System.Windows.Forms.Label      lblLayersHdr   = null!;
        private System.Windows.Forms.Panel      pnlLayers      = null!;
        private System.Windows.Forms.Button     btnSelectAll   = null!;
        private System.Windows.Forms.Button     btnSelectNone  = null!;
        private System.Windows.Forms.GroupBox   grpOptions     = null!;
        private System.Windows.Forms.CheckBox   chkDrillMerge  = null!;
        private System.Windows.Forms.CheckBox   chkZipOutput   = null!;
        private System.Windows.Forms.ProgressBar progressBar   = null!;
        private System.Windows.Forms.Label      lblStatus      = null!;
        private System.Windows.Forms.Button     btnExport      = null!;
        private System.Windows.Forms.Button     btnClose       = null!;

        protected override void Dispose(bool disposing)
        {
            if (disposing && components != null) components.Dispose();
            base.Dispose(disposing);
        }

        private void InitializeComponent()
        {
            components    = new System.ComponentModel.Container();
            lblTitle      = new System.Windows.Forms.Label();
            lblLayersHdr  = new System.Windows.Forms.Label();
            pnlLayers     = new System.Windows.Forms.Panel();
            btnSelectAll  = new System.Windows.Forms.Button();
            btnSelectNone = new System.Windows.Forms.Button();
            grpOptions    = new System.Windows.Forms.GroupBox();
            chkDrillMerge = new System.Windows.Forms.CheckBox();
            chkZipOutput  = new System.Windows.Forms.CheckBox();
            progressBar   = new System.Windows.Forms.ProgressBar();
            lblStatus     = new System.Windows.Forms.Label();
            btnExport     = new System.Windows.Forms.Button();
            btnClose      = new System.Windows.Forms.Button();

            SuspendLayout();

            // Form
            Text            = "Gerber 파일 내보내기";
            Size            = new System.Drawing.Size(520, 560);
            MinimumSize     = new System.Drawing.Size(480, 500);
            StartPosition   = System.Windows.Forms.FormStartPosition.CenterParent;
            BackColor       = Theme.BgTertiary;
            ForeColor       = Theme.TextPrimary;
            Font            = Theme.FontNormal;
            FormBorderStyle = System.Windows.Forms.FormBorderStyle.Sizable;

            // lblTitle
            lblTitle.Text      = "📤  Gerber 파일 내보내기";
            lblTitle.Font      = Theme.FontHeader;
            lblTitle.ForeColor = Theme.TextPrimary;
            lblTitle.AutoSize  = true;
            lblTitle.Location  = new System.Drawing.Point(16, 14);

            // lblLayersHdr
            lblLayersHdr.Text      = "레이어 선택";
            lblLayersHdr.Font      = Theme.FontBold;
            lblLayersHdr.ForeColor = Theme.TextSecondary;
            lblLayersHdr.AutoSize  = true;
            lblLayersHdr.Location  = new System.Drawing.Point(16, 46);

            // pnlLayers
            pnlLayers.Location    = new System.Drawing.Point(16, 66);
            pnlLayers.Size        = new System.Drawing.Size(472, 248);
            pnlLayers.Anchor      = System.Windows.Forms.AnchorStyles.Top
                                  | System.Windows.Forms.AnchorStyles.Left
                                  | System.Windows.Forms.AnchorStyles.Right;
            pnlLayers.BackColor   = Theme.BgSecondary;
            pnlLayers.BorderStyle = System.Windows.Forms.BorderStyle.None;
            pnlLayers.AutoScroll  = true;
            pnlLayers.Padding     = new System.Windows.Forms.Padding(4);

            // btnSelectAll
            btnSelectAll.Text      = "전체 선택";
            btnSelectAll.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            btnSelectAll.BackColor = Theme.BgHover;
            btnSelectAll.ForeColor = Theme.TextSecondary;
            btnSelectAll.Font      = Theme.FontSmall;
            btnSelectAll.Size      = new System.Drawing.Size(80, 24);
            btnSelectAll.Location  = new System.Drawing.Point(16, 322);
            btnSelectAll.FlatAppearance.BorderColor = Theme.BorderDefault;
            btnSelectAll.Click    += btnSelectAll_Click;

            // btnSelectNone
            btnSelectNone.Text      = "전체 해제";
            btnSelectNone.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            btnSelectNone.BackColor = Theme.BgHover;
            btnSelectNone.ForeColor = Theme.TextSecondary;
            btnSelectNone.Font      = Theme.FontSmall;
            btnSelectNone.Size      = new System.Drawing.Size(80, 24);
            btnSelectNone.Location  = new System.Drawing.Point(102, 322);
            btnSelectNone.FlatAppearance.BorderColor = Theme.BorderDefault;
            btnSelectNone.Click    += btnSelectNone_Click;

            // grpOptions
            grpOptions.Text      = "옵션";
            grpOptions.ForeColor = Theme.TextSecondary;
            grpOptions.Font      = Theme.FontNormal;
            grpOptions.Location  = new System.Drawing.Point(16, 354);
            grpOptions.Size      = new System.Drawing.Size(472, 72);
            grpOptions.Anchor    = System.Windows.Forms.AnchorStyles.Top
                                 | System.Windows.Forms.AnchorStyles.Left
                                 | System.Windows.Forms.AnchorStyles.Right;

            chkDrillMerge.Text      = "드릴 파일 병합 (PTH + NPTH)";
            chkDrillMerge.ForeColor = Theme.TextPrimary;
            chkDrillMerge.Checked   = true;
            chkDrillMerge.AutoSize  = true;
            chkDrillMerge.Location  = new System.Drawing.Point(12, 22);

            chkZipOutput.Text      = "결과물 ZIP 압축";
            chkZipOutput.ForeColor = Theme.TextPrimary;
            chkZipOutput.Checked   = true;
            chkZipOutput.AutoSize  = true;
            chkZipOutput.Location  = new System.Drawing.Point(12, 46);

            grpOptions.Controls.AddRange(new System.Windows.Forms.Control[] { chkDrillMerge, chkZipOutput });

            // progressBar
            progressBar.Location = new System.Drawing.Point(16, 438);
            progressBar.Size     = new System.Drawing.Size(472, 14);
            progressBar.Anchor   = System.Windows.Forms.AnchorStyles.Bottom
                                 | System.Windows.Forms.AnchorStyles.Left
                                 | System.Windows.Forms.AnchorStyles.Right;
            progressBar.Style    = System.Windows.Forms.ProgressBarStyle.Continuous;
            progressBar.Minimum  = 0;
            progressBar.Maximum  = 100;
            progressBar.Value    = 0;

            // lblStatus
            lblStatus.Text      = "내보낼 폴더를 선택하고 [내보내기] 버튼을 클릭하세요.";
            lblStatus.ForeColor = Theme.TextMuted;
            lblStatus.Font      = Theme.FontSmall;
            lblStatus.AutoSize  = false;
            lblStatus.Size      = new System.Drawing.Size(472, 18);
            lblStatus.Location  = new System.Drawing.Point(16, 456);
            lblStatus.Anchor    = System.Windows.Forms.AnchorStyles.Bottom
                                | System.Windows.Forms.AnchorStyles.Left
                                | System.Windows.Forms.AnchorStyles.Right;

            // btnExport
            btnExport.Text        = "내보내기…";
            btnExport.FlatStyle   = System.Windows.Forms.FlatStyle.Flat;
            btnExport.BackColor   = Theme.AccentMuted;
            btnExport.ForeColor   = Theme.AccentPrimary;
            btnExport.Font        = Theme.FontNormal;
            btnExport.Cursor      = System.Windows.Forms.Cursors.Hand;
            btnExport.Size        = new System.Drawing.Size(110, 32);
            btnExport.Anchor      = System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Right;
            btnExport.Location    = new System.Drawing.Point(472 - 212, 486);
            btnExport.FlatAppearance.BorderColor = Theme.AccentMuted;
            btnExport.Click      += btnExport_Click;

            // btnClose
            btnClose.Text        = "닫기";
            btnClose.FlatStyle   = System.Windows.Forms.FlatStyle.Flat;
            btnClose.BackColor   = Theme.BgHover;
            btnClose.ForeColor   = Theme.TextSecondary;
            btnClose.Font        = Theme.FontNormal;
            btnClose.Cursor      = System.Windows.Forms.Cursors.Hand;
            btnClose.Size        = new System.Drawing.Size(90, 32);
            btnClose.Anchor      = System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Right;
            btnClose.Location    = new System.Drawing.Point(472 - 96, 486);
            btnClose.FlatAppearance.BorderColor = Theme.BorderDefault;
            btnClose.Click      += btnClose_Click;

            Controls.AddRange(new System.Windows.Forms.Control[]
            {
                lblTitle, lblLayersHdr, pnlLayers,
                btnSelectAll, btnSelectNone,
                grpOptions,
                progressBar, lblStatus,
                btnExport, btnClose
            });

            ResumeLayout(false);
        }
    }
}
