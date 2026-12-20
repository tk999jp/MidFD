namespace MidFD;

partial class ImageViewerForm
{
    private System.ComponentModel.IContainer components = null;

    protected override void Dispose(bool disposing)
    {
        if (disposing && (components != null))
        {
            components.Dispose();
        }
        base.Dispose(disposing);
    }

    private void InitializeComponent()
    {
        this.components = new System.ComponentModel.Container();
        this.imageScrollPanel = new System.Windows.Forms.Panel();
        this.pictureBox1 = new System.Windows.Forms.PictureBox();
        this.menuStrip1 = new System.Windows.Forms.MenuStrip();
        this.menuFile = new System.Windows.Forms.ToolStripMenuItem();
        this.menuOpen = new System.Windows.Forms.ToolStripMenuItem();
        this.menuSaveAs = new System.Windows.Forms.ToolStripMenuItem();
        this.menuClose = new System.Windows.Forms.ToolStripMenuItem();
        this.menuEdit = new System.Windows.Forms.ToolStripMenuItem();
        this.menuCopy = new System.Windows.Forms.ToolStripMenuItem();
        this.menuPaste = new System.Windows.Forms.ToolStripMenuItem();
        this.statusStrip1 = new System.Windows.Forms.StatusStrip();
        this.statusLabel = new System.Windows.Forms.ToolStripStatusLabel();
        this.decoderStatusLabel = new System.Windows.Forms.ToolStripStatusLabel();
        this._imagePresentationLockButton = new System.Windows.Forms.ToolStripButton();
        this.imageScrollPanel.SuspendLayout();
        ((System.ComponentModel.ISupportInitialize)(this.pictureBox1)).BeginInit();
        this.menuStrip1.SuspendLayout();
        this.statusStrip1.SuspendLayout();
        this.SuspendLayout();
        //
        // imageScrollPanel
        //
        this.imageScrollPanel.AutoScroll = true;
        this.imageScrollPanel.Controls.Add(this.pictureBox1);
        this.imageScrollPanel.Dock = System.Windows.Forms.DockStyle.Fill;
        this.imageScrollPanel.Location = new System.Drawing.Point(0, 24);
        this.imageScrollPanel.Name = "imageScrollPanel";
        this.imageScrollPanel.Size = new System.Drawing.Size(800, 426);
        this.imageScrollPanel.TabIndex = 2;
        //
        // pictureBox1
        //
        this.pictureBox1.Location = new System.Drawing.Point(0, 0);
        this.pictureBox1.Name = "pictureBox1";
        this.pictureBox1.Size = new System.Drawing.Size(640, 360);
        this.pictureBox1.SizeMode = System.Windows.Forms.PictureBoxSizeMode.StretchImage;
        this.pictureBox1.TabIndex = 0;
        this.pictureBox1.TabStop = false;
        this.pictureBox1.BackColor = System.Drawing.SystemColors.Control;
        //
        // menuStrip1
        //
        this.menuStrip1.Items.AddRange(new System.Windows.Forms.ToolStripItem[] {
        this.menuFile,
        this.menuEdit});
        this.menuStrip1.Location = new System.Drawing.Point(0, 0);
        this.menuStrip1.Name = "menuStrip1";
        this.menuStrip1.Size = new System.Drawing.Size(800, 24);
        this.menuStrip1.TabIndex = 1;
        this.menuStrip1.Text = "menuStrip1";
        //
        // menuFile
        //
        this.menuFile.DropDownItems.AddRange(new System.Windows.Forms.ToolStripItem[] {
        this.menuOpen,
        this.menuSaveAs,
        this.menuClose});
        this.menuFile.Name = "menuFile";
        this.menuFile.Size = new System.Drawing.Size(37, 20);
        this.menuFile.Text = MidFD.Localization.AppLocalization.Current.Get("viewer.menu.file");
        //
        // menuOpen
        //
        this.menuOpen.Name = "menuOpen";
        this.menuOpen.ShortcutKeys = ((System.Windows.Forms.Keys)((System.Windows.Forms.Keys.Control | System.Windows.Forms.Keys.O)));
        this.menuOpen.Size = new System.Drawing.Size(204, 22);
        this.menuOpen.Text = MidFD.Localization.AppLocalization.Current.Get("viewer.menu.open");
        this.menuOpen.Click += new System.EventHandler(this.menuOpen_Click);
        //
        // menuSaveAs
        //
        this.menuSaveAs.Name = "menuSaveAs";
        this.menuSaveAs.ShortcutKeys = ((System.Windows.Forms.Keys)((System.Windows.Forms.Keys.Control | System.Windows.Forms.Keys.Shift | System.Windows.Forms.Keys.S)));
        this.menuSaveAs.Size = new System.Drawing.Size(204, 22);
        this.menuSaveAs.Text = MidFD.Localization.AppLocalization.Current.Get("viewer.menu.saveAs");
        this.menuSaveAs.Click += new System.EventHandler(this.menuSaveAs_Click);
        //
        // menuClose
        //
        this.menuClose.Name = "menuClose";
        this.menuClose.Size = new System.Drawing.Size(204, 22);
        this.menuClose.Text = MidFD.Localization.AppLocalization.Current.Get("common.close");
        this.menuClose.Click += new System.EventHandler(this.menuClose_Click);
        //
        // menuEdit
        //
        this.menuEdit.DropDownItems.AddRange(new System.Windows.Forms.ToolStripItem[] {
        this.menuCopy,
        this.menuPaste});
        this.menuEdit.Name = "menuEdit";
        this.menuEdit.Size = new System.Drawing.Size(39, 20);
        this.menuEdit.Text = MidFD.Localization.AppLocalization.Current.Get("viewer.menu.edit");
        //
        // menuCopy
        //
        this.menuCopy.Name = "menuCopy";
        this.menuCopy.ShortcutKeys = ((System.Windows.Forms.Keys)((System.Windows.Forms.Keys.Control | System.Windows.Forms.Keys.C)));
        this.menuCopy.Size = new System.Drawing.Size(180, 22);
        this.menuCopy.Text = MidFD.Localization.AppLocalization.Current.Get("viewer.menu.copyImage");
        this.menuCopy.Click += new System.EventHandler(this.menuCopy_Click);
        //
        // menuPaste
        //
        this.menuPaste.Name = "menuPaste";
        this.menuPaste.ShortcutKeys = ((System.Windows.Forms.Keys)((System.Windows.Forms.Keys.Control | System.Windows.Forms.Keys.V)));
        this.menuPaste.Size = new System.Drawing.Size(180, 22);
        this.menuPaste.Text = MidFD.Localization.AppLocalization.Current.Get("viewer.menu.pasteImage");
        this.menuPaste.Click += new System.EventHandler(this.menuPaste_Click);
        //
        // statusStrip1
        //
        this.statusStrip1.Items.AddRange(new System.Windows.Forms.ToolStripItem[] {
        this.statusLabel,
        this.decoderStatusLabel,
        this._imagePresentationLockButton});
        this.statusStrip1.Location = new System.Drawing.Point(0, 428);
        this.statusStrip1.Name = "statusStrip1";
        this.statusStrip1.Size = new System.Drawing.Size(800, 22);
        this.statusStrip1.TabIndex = 3;
        this.statusStrip1.BackColor = System.Drawing.SystemColors.Control;
        this.statusStrip1.ForeColor = System.Drawing.SystemColors.ControlText;
        //
        // statusLabel
        //
        this.statusLabel.Name = "statusLabel";
        this.statusLabel.Size = new System.Drawing.Size(39, 17);
        this.statusLabel.Spring = true;
        this.statusLabel.TextAlign = System.Drawing.ContentAlignment.MiddleLeft;
        this.statusLabel.BackColor = System.Drawing.SystemColors.Control;
        this.statusLabel.ForeColor = System.Drawing.SystemColors.ControlText;
        this.statusLabel.Text = MidFD.Localization.AppLocalization.Current.Format("viewer.status.zoomPercent", 0);
        //
        // decoderStatusLabel
        //
        this.decoderStatusLabel.Alignment = System.Windows.Forms.ToolStripItemAlignment.Right;
        this.decoderStatusLabel.Name = "decoderStatusLabel";
        this.decoderStatusLabel.Size = new System.Drawing.Size(0, 17);
        this.decoderStatusLabel.BackColor = System.Drawing.SystemColors.Control;
        this.decoderStatusLabel.ForeColor = System.Drawing.SystemColors.ControlText;
        this.decoderStatusLabel.Text = "";
        //
        // _imagePresentationLockButton
        //
        this._imagePresentationLockButton.Alignment = System.Windows.Forms.ToolStripItemAlignment.Right;
        this._imagePresentationLockButton.AccessibleName = MidFD.Localization.AppLocalization.Current.Get("viewer.lock.following");
        this._imagePresentationLockButton.AccessibleDescription = MidFD.Localization.AppLocalization.Current.Get("viewer.lock.followingDescription");
        this._imagePresentationLockButton.AccessibleRole = System.Windows.Forms.AccessibleRole.CheckButton;
        this._imagePresentationLockButton.AutoSize = true;
        this._imagePresentationLockButton.CheckOnClick = false;
        this._imagePresentationLockButton.DisplayStyle = System.Windows.Forms.ToolStripItemDisplayStyle.Text;
        this._imagePresentationLockButton.Enabled = false;
        this._imagePresentationLockButton.Name = "imagePresentationLockButton";
        this._imagePresentationLockButton.Overflow = System.Windows.Forms.ToolStripItemOverflow.Never;
        this._imagePresentationLockButton.Size = new System.Drawing.Size(111, 17);
        this._imagePresentationLockButton.Text = MidFD.Localization.AppLocalization.Current.Get("viewer.lock.following");
        this._imagePresentationLockButton.ToolTipText = MidFD.Localization.AppLocalization.Current.Get("viewer.lock.followingTooltip");
        this._imagePresentationLockButton.Visible = false;
        //
        // ImageViewerForm
        //
        this.AutoScaleDimensions = new System.Drawing.SizeF(96F, 96F);
        this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Dpi;
        this.ClientSize = new System.Drawing.Size(800, 450);
        this.MinimumSize = new System.Drawing.Size(560, 320);
        this.Controls.Add(this.imageScrollPanel);
        this.Controls.Add(this.statusStrip1);
        this.Controls.Add(this.menuStrip1);
        this.MainMenuStrip = this.menuStrip1;
        this.Name = "ImageViewerForm";
        this.Text = "MidFD Image Viewer";
        this.BackColor = System.Drawing.SystemColors.Control;
        this.imageScrollPanel.ResumeLayout(false);
        ((System.ComponentModel.ISupportInitialize)(this.pictureBox1)).EndInit();
        this.menuStrip1.ResumeLayout(false);
        this.menuStrip1.PerformLayout();
        this.statusStrip1.ResumeLayout(false);
        this.statusStrip1.PerformLayout();
        this.ResumeLayout(false);
        this.PerformLayout();
    }

    private System.Windows.Forms.Panel imageScrollPanel;
    private System.Windows.Forms.PictureBox pictureBox1;
    private System.Windows.Forms.MenuStrip menuStrip1;
    private System.Windows.Forms.ToolStripMenuItem menuFile;
    private System.Windows.Forms.ToolStripMenuItem menuOpen;
    private System.Windows.Forms.ToolStripMenuItem menuSaveAs;
    private System.Windows.Forms.ToolStripMenuItem menuClose;
    private System.Windows.Forms.ToolStripMenuItem menuEdit;
    private System.Windows.Forms.ToolStripMenuItem menuCopy;
    private System.Windows.Forms.ToolStripMenuItem menuPaste;
    private System.Windows.Forms.StatusStrip statusStrip1;
    private System.Windows.Forms.ToolStripStatusLabel statusLabel;
    private System.Windows.Forms.ToolStripStatusLabel decoderStatusLabel;
    private System.Windows.Forms.ToolStripButton _imagePresentationLockButton;
}
