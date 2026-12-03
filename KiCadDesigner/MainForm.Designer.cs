using KiCadDesigner.Controls;

namespace KiCadDesigner
{
    partial class MainForm
    {
        private System.ComponentModel.IContainer components = null;

        // ── 공용 컨트롤 필드
        private System.Windows.Forms.StatusStrip  AppStatusStrip = null!;
        private System.Windows.Forms.ToolStripStatusLabel _statusLabel = null!;
        private System.Windows.Forms.TreeView     AppTreeView = null!;

        // StatusBar 텍스트 프로퍼티 (AppStatusBar.Text 형식 호환)
        private AppStatusBarProxy AppStatusBar = null!;

        // ── 메뉴 아이템 필드 (이벤트 연결용)
        private System.Windows.Forms.MenuStrip         menuStrip;
        private System.Windows.Forms.ToolStripMenuItem tsmiFile;
        private System.Windows.Forms.ToolStripMenuItem tsmiNew;
        private System.Windows.Forms.ToolStripMenuItem tsmiOpen;
        private System.Windows.Forms.ToolStripMenuItem tsmiSave;
        private System.Windows.Forms.ToolStripMenuItem tsmiSaveAs;
        private System.Windows.Forms.ToolStripMenuItem tsmiExit;
        private System.Windows.Forms.ToolStripMenuItem tsmiEdit;
        private System.Windows.Forms.ToolStripMenuItem tsmiUndo;
        private System.Windows.Forms.ToolStripMenuItem tsmiRedo;
        private System.Windows.Forms.ToolStripMenuItem tsmiView;
        private System.Windows.Forms.ToolStripMenuItem tsmiZoomIn;
        private System.Windows.Forms.ToolStripMenuItem tsmiZoomOut;
        private System.Windows.Forms.ToolStripMenuItem tsmiZoomFit;
        private System.Windows.Forms.ToolStripMenuItem tsmiGrid;
        private System.Windows.Forms.ToolStripMenuItem tsmiPlace;
        private System.Windows.Forms.ToolStripMenuItem tsmiTools;
        private System.Windows.Forms.ToolStripMenuItem tsmiDrc;
        private System.Windows.Forms.ToolStripMenuItem tsmiGerber;
        private System.Windows.Forms.ToolStripMenuItem tsmiHelp;
        private System.Windows.Forms.ToolStripMenuItem tsmiAbout;
        private System.Windows.Forms.ToolStripMenuItem tsmiInfo;

        protected override void Dispose(bool disposing)
        {
            if (disposing && components != null)
                components.Dispose();
            base.Dispose(disposing);
        }

        private void InitializeComponent()
        {
            components = new System.ComponentModel.Container();

            // ── MenuStrip
            menuStrip   = new System.Windows.Forms.MenuStrip();
            tsmiFile    = new System.Windows.Forms.ToolStripMenuItem();
            tsmiNew     = new System.Windows.Forms.ToolStripMenuItem();
            tsmiOpen    = new System.Windows.Forms.ToolStripMenuItem();
            tsmiSave    = new System.Windows.Forms.ToolStripMenuItem();
            tsmiSaveAs  = new System.Windows.Forms.ToolStripMenuItem();
            tsmiExit    = new System.Windows.Forms.ToolStripMenuItem();
            tsmiEdit    = new System.Windows.Forms.ToolStripMenuItem();
            tsmiUndo    = new System.Windows.Forms.ToolStripMenuItem();
            tsmiRedo    = new System.Windows.Forms.ToolStripMenuItem();
            tsmiView    = new System.Windows.Forms.ToolStripMenuItem();
            tsmiZoomIn  = new System.Windows.Forms.ToolStripMenuItem();
            tsmiZoomOut = new System.Windows.Forms.ToolStripMenuItem();
            tsmiZoomFit = new System.Windows.Forms.ToolStripMenuItem();
            tsmiGrid    = new System.Windows.Forms.ToolStripMenuItem();
            tsmiPlace   = new System.Windows.Forms.ToolStripMenuItem();
            tsmiTools   = new System.Windows.Forms.ToolStripMenuItem();
            tsmiDrc     = new System.Windows.Forms.ToolStripMenuItem();
            tsmiGerber  = new System.Windows.Forms.ToolStripMenuItem();
            tsmiHelp    = new System.Windows.Forms.ToolStripMenuItem();
            tsmiAbout   = new System.Windows.Forms.ToolStripMenuItem();
            tsmiInfo    = new System.Windows.Forms.ToolStripMenuItem();

            menuStrip.SuspendLayout();
            SuspendLayout();

            // menuStrip
            menuStrip.BackColor = Theme.BgPrimary;
            menuStrip.ForeColor = Theme.TextPrimary;
            menuStrip.Renderer  = new DarkMenuRenderer();
            menuStrip.Items.AddRange(new System.Windows.Forms.ToolStripItem[]
            {
                tsmiFile, tsmiEdit, tsmiView, tsmiPlace, tsmiTools, tsmiHelp, tsmiInfo
            });
            menuStrip.Location = new System.Drawing.Point(0, 0);
            menuStrip.Name     = "menuStrip";
            menuStrip.Size     = new System.Drawing.Size(1480, 24);
            menuStrip.TabIndex = 0;

            // ── 파일 메뉴
            tsmiFile.Text       = "파일(&F)";
            tsmiFile.ForeColor  = Theme.TextPrimary;
            tsmiNew.Text        = "새 프로젝트(&N)";
            tsmiNew.ShortcutKeys = System.Windows.Forms.Keys.Control | System.Windows.Forms.Keys.N;
            tsmiNew.ForeColor   = Theme.TextPrimary;
            tsmiOpen.Text       = "열기(&O)...";
            tsmiOpen.ShortcutKeys = System.Windows.Forms.Keys.Control | System.Windows.Forms.Keys.O;
            tsmiOpen.ForeColor  = Theme.TextPrimary;
            tsmiSave.Text       = "저장(&S)";
            tsmiSave.ShortcutKeys = System.Windows.Forms.Keys.Control | System.Windows.Forms.Keys.S;
            tsmiSave.ForeColor  = Theme.TextPrimary;
            tsmiSaveAs.Text     = "다른 이름으로 저장...";
            tsmiSaveAs.ForeColor = Theme.TextPrimary;
            tsmiExit.Text       = "종료(&X)";
            tsmiFile.DropDownItems.AddRange(new System.Windows.Forms.ToolStripItem[]
            {
                tsmiNew,
                tsmiOpen,
                new System.Windows.Forms.ToolStripSeparator(),
                tsmiSave,
                tsmiSaveAs,
                new System.Windows.Forms.ToolStripSeparator(),
                tsmiExit
            });

            // ── 편집 메뉴
            tsmiEdit.Text      = "편집(&E)";
            tsmiEdit.ForeColor = Theme.TextPrimary;
            tsmiUndo.Text      = "실행취소(&Z)";
            tsmiUndo.ShortcutKeys = System.Windows.Forms.Keys.Control | System.Windows.Forms.Keys.Z;
            tsmiUndo.ForeColor = Theme.TextPrimary;
            tsmiRedo.Text      = "다시실행(&Y)";
            tsmiRedo.ShortcutKeys = System.Windows.Forms.Keys.Control | System.Windows.Forms.Keys.Y;
            tsmiRedo.ForeColor = Theme.TextPrimary;
            tsmiEdit.DropDownItems.AddRange(new System.Windows.Forms.ToolStripItem[]
            {
                tsmiUndo,
                tsmiRedo,
                new System.Windows.Forms.ToolStripSeparator(),
                new System.Windows.Forms.ToolStripSeparator(),
            });

            // ── 보기 메뉴
            tsmiView.Text        = "보기(&V)";
            tsmiView.ForeColor   = Theme.TextPrimary;
            tsmiZoomIn.Text      = "줌 인";
            tsmiZoomIn.ForeColor = Theme.TextPrimary;
            tsmiZoomOut.Text     = "줌 아웃";
            tsmiZoomOut.ForeColor = Theme.TextPrimary;
            tsmiZoomFit.Text     = "뷰 초기화";
            tsmiZoomFit.ForeColor = Theme.TextPrimary;
            tsmiGrid.Text        = "그리드 표시/숨김(&G)";
            tsmiGrid.ForeColor   = Theme.TextPrimary;
            tsmiView.DropDownItems.AddRange(new System.Windows.Forms.ToolStripItem[]
            {
                tsmiZoomIn, tsmiZoomOut, tsmiZoomFit,
                new System.Windows.Forms.ToolStripSeparator(),
                tsmiGrid,
                new System.Windows.Forms.ToolStripMenuItem("레이어 패널")  { ForeColor = Theme.TextPrimary },
                new System.Windows.Forms.ToolStripMenuItem("3D 뷰어")     { ForeColor = Theme.TextPrimary },
            });

            // ── 배치 메뉴
            tsmiPlace.Text      = "배치(&P)";
            tsmiPlace.ForeColor = Theme.TextPrimary;
            tsmiPlace.DropDownItems.AddRange(new System.Windows.Forms.ToolStripItem[]
            {
                new System.Windows.Forms.ToolStripMenuItem("트랙(&W)")  { ForeColor = Theme.TextPrimary },
                new System.Windows.Forms.ToolStripMenuItem("비아(&V)")  { ForeColor = Theme.TextPrimary },
                new System.Windows.Forms.ToolStripMenuItem("패드(&P)")  { ForeColor = Theme.TextPrimary },
                new System.Windows.Forms.ToolStripMenuItem("존(&Z)")    { ForeColor = Theme.TextPrimary },
                new System.Windows.Forms.ToolStripMenuItem("텍스트(&T)"){ ForeColor = Theme.TextPrimary },
                new System.Windows.Forms.ToolStripMenuItem("라인(&L)")  { ForeColor = Theme.TextPrimary },
            });

            // ── 도구 메뉴
            tsmiTools.Text      = "도구(&T)";
            tsmiTools.ForeColor = Theme.TextPrimary;
            tsmiDrc.Text        = "DRC 실행";
            tsmiDrc.ForeColor   = Theme.TextPrimary;
            tsmiGerber.Text     = "Gerber 출력";
            tsmiGerber.ForeColor = Theme.TextPrimary;
            tsmiTools.DropDownItems.AddRange(new System.Windows.Forms.ToolStripItem[]
            {
                tsmiDrc,
                new System.Windows.Forms.ToolStripMenuItem("풋프린트 편집기") { ForeColor = Theme.TextPrimary },
                new System.Windows.Forms.ToolStripMenuItem("심볼 편집기")     { ForeColor = Theme.TextPrimary },
                new System.Windows.Forms.ToolStripSeparator(),
                tsmiGerber,
                
                new System.Windows.Forms.ToolStripMenuItem("BOM 출력")       { ForeColor = Theme.TextPrimary },
            });

            // ── 도움말
            tsmiHelp.Text      = "도움말(&H)";
            tsmiHelp.ForeColor = Theme.TextPrimary;
            tsmiInfo.Text      = "정보(&I)";
            tsmiInfo.ForeColor = Theme.TextPrimary;
            tsmiAbout.Text     = $"About · 버전 {StartupSplash.Version}";
            tsmiAbout.ForeColor = Theme.TextPrimary;
            tsmiInfo.DropDownItems.Add(tsmiAbout);

            // ── Form
            AutoScaleDimensions = new System.Drawing.SizeF(7F, 15F);
            AutoScaleMode       = System.Windows.Forms.AutoScaleMode.Font;
            ClientSize          = new System.Drawing.Size(1480, 920);
            MinimumSize         = new System.Drawing.Size(900, 600);
            StartPosition       = System.Windows.Forms.FormStartPosition.CenterScreen;
            Text                = "KiCad PCB Designer  —  [MyProject.kicad_pcb]";
            MainMenuStrip       = menuStrip;
            Controls.Add(menuStrip);

            // ── StatusStrip
            AppStatusStrip = new System.Windows.Forms.StatusStrip();
            _statusLabel   = new System.Windows.Forms.ToolStripStatusLabel();
            _statusLabel.Text      = "준비";
            _statusLabel.ForeColor = Theme.TextPrimary;
            AppStatusStrip.Items.Add(_statusLabel);
            AppStatusStrip.BackColor = Theme.BgTertiary;
            AppStatusStrip.Dock      = System.Windows.Forms.DockStyle.Bottom;
            Controls.Add(AppStatusStrip);

            // ── TreeView
            AppTreeView = new System.Windows.Forms.TreeView();

            // ── StatusBar 프록시 초기화
            AppStatusBar = new AppStatusBarProxy(_statusLabel);

            // ── 이벤트 연결
            tsmiNew.Click    += tsmiNew_Click;
            tsmiOpen.Click   += tsmiOpen_Click;
            tsmiSave.Click   += tsmiSave_Click;
            tsmiSaveAs.Click += tsmiSaveAs_Click;
            tsmiExit.Click   += tsmiExit_Click;
            tsmiUndo.Click += (_, _) => { if (_editorTabs.SelectedIndex == 0) _schCanvas.Undo(); else _pcbCanvas.Undo(); };
            tsmiRedo.Click += (_, _) => { if (_editorTabs.SelectedIndex == 0) _schCanvas.Redo(); else _pcbCanvas.Redo(); };
            tsmiZoomFit.Click+= tsmiZoomFit_Click;
            tsmiDrc.Click    += tsmiRunDrc_Click;
            tsmiGerber.Click += tsmiGerber_Click;
            tsmiAbout.Click  += tsmiAbout_Click;

            menuStrip.ResumeLayout(false);
            menuStrip.PerformLayout();
            ResumeLayout(false);
            PerformLayout();
        }
    }

    // StatusBar.Text 형식 접근을 위한 프록시 클래스
    internal sealed class AppStatusBarProxy
    {
        private readonly System.Windows.Forms.ToolStripStatusLabel _lbl;
        public AppStatusBarProxy(System.Windows.Forms.ToolStripStatusLabel lbl) => _lbl = lbl;
        public string Text
        {
            get => _lbl.Text;
            set => _lbl.Text = value;
        }
    }
}
