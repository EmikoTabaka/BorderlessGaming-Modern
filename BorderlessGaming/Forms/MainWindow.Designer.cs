// Copyright (c) AndrewMD5; Modified in 2026 by EmikoTabaka — Borderless Gaming Modern (.NET 8 x64 fork) — Licensed under GNU GPLv2.
namespace BorderlessGaming.Forms
{
    partial class MainWindow
    {
        private System.ComponentModel.IContainer components = null;
        private Microsoft.Web.WebView2.WinForms.WebView2 webView;
        private System.Windows.Forms.NotifyIcon trayIcon;
        private System.Windows.Forms.ContextMenuStrip trayIconContextMenu;
        private System.Windows.Forms.ToolStripMenuItem openToolStripMenuItem;
        private System.Windows.Forms.ToolStripMenuItem pauseAutoToolStripMenuItem;
        private System.Windows.Forms.ToolStripMenuItem scanSteamToolStripMenuItem;
        private System.Windows.Forms.ToolStripSeparator traySeparator;
        private System.Windows.Forms.ToolStripMenuItem exitToolStripMenuItem;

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
            this.webView = new Microsoft.Web.WebView2.WinForms.WebView2();
            this.trayIcon = new System.Windows.Forms.NotifyIcon(this.components);
            this.trayIconContextMenu = new System.Windows.Forms.ContextMenuStrip(this.components);
            this.openToolStripMenuItem = new System.Windows.Forms.ToolStripMenuItem();
            this.pauseAutoToolStripMenuItem = new System.Windows.Forms.ToolStripMenuItem();
            this.scanSteamToolStripMenuItem = new System.Windows.Forms.ToolStripMenuItem();
            this.traySeparator = new System.Windows.Forms.ToolStripSeparator();
            this.exitToolStripMenuItem = new System.Windows.Forms.ToolStripMenuItem();
            ((System.ComponentModel.ISupportInitialize)(this.webView)).BeginInit();
            this.trayIconContextMenu.SuspendLayout();
            this.SuspendLayout();

            // webView
            this.webView.AllowExternalDrop = true;
            this.webView.CreationProperties = null;
            this.webView.DefaultBackgroundColor = System.Drawing.Color.FromArgb(255, 11, 10, 12);
            this.webView.Dock = System.Windows.Forms.DockStyle.Fill;
            this.webView.Location = new System.Drawing.Point(2, 2);
            this.webView.Name = "webView";
            this.webView.Size = new System.Drawing.Size(1056, 696);
            this.webView.TabIndex = 0;

            // trayIcon
            this.trayIcon.ContextMenuStrip = this.trayIconContextMenu;
            this.trayIcon.Text = "Borderless Gaming Modern";
            this.trayIcon.Visible = true;
            this.trayIcon.DoubleClick += new System.EventHandler(this.trayIcon_DoubleClick);

            // trayIconContextMenu
            this.trayIconContextMenu.Items.AddRange(new System.Windows.Forms.ToolStripItem[] {
                this.openToolStripMenuItem,
                this.pauseAutoToolStripMenuItem,
                this.scanSteamToolStripMenuItem,
                this.traySeparator,
                this.exitToolStripMenuItem
            });
            this.trayIconContextMenu.Name = "trayIconContextMenu";

            // openToolStripMenuItem
            this.openToolStripMenuItem.Name = "openToolStripMenuItem";
            this.openToolStripMenuItem.Text = "Open";
            this.openToolStripMenuItem.Click += new System.EventHandler(this.trayIcon_DoubleClick);

            // pauseAutoToolStripMenuItem
            this.pauseAutoToolStripMenuItem.CheckOnClick = true;
            this.pauseAutoToolStripMenuItem.Name = "pauseAutoToolStripMenuItem";
            this.pauseAutoToolStripMenuItem.Text = "Pause Automation";
            this.pauseAutoToolStripMenuItem.Click += new System.EventHandler(this.pauseAutoToolStripMenuItem_Click);

            // scanSteamToolStripMenuItem
            this.scanSteamToolStripMenuItem.Name = "scanSteamToolStripMenuItem";
            this.scanSteamToolStripMenuItem.Text = "Scan Installed Games";
            this.scanSteamToolStripMenuItem.Click += new System.EventHandler(this.scanSteamToolStripMenuItem_Click);

            // traySeparator
            this.traySeparator.Name = "traySeparator";

            // exitToolStripMenuItem
            this.exitToolStripMenuItem.Name = "exitToolStripMenuItem";
            this.exitToolStripMenuItem.Text = "Exit";
            this.exitToolStripMenuItem.Click += new System.EventHandler(this.exitToolStripMenuItem_Click);

            // MainWindow
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Dpi;
            this.BackColor = System.Drawing.Color.FromArgb(11, 10, 12);
            this.ClientSize = new System.Drawing.Size(1060, 700);
            this.Controls.Add(this.webView);
            this.FormBorderStyle = System.Windows.Forms.FormBorderStyle.None;
            this.MinimumSize = new System.Drawing.Size(880, 560);
            this.Name = "MainWindow";
            this.Padding = new System.Windows.Forms.Padding(2);
            this.StartPosition = System.Windows.Forms.FormStartPosition.CenterScreen;
            this.Text = "Borderless Gaming Modern";
            this.Load += new System.EventHandler(this.MainWindow_Load);
            this.Shown += new System.EventHandler(this.MainWindow_Shown);
            this.FormClosing += new System.Windows.Forms.FormClosingEventHandler(this.MainWindow_FormClosing);
            this.Resize += new System.EventHandler(this.MainWindow_Resize);

            ((System.ComponentModel.ISupportInitialize)(this.webView)).EndInit();
            this.trayIconContextMenu.ResumeLayout(false);
            this.ResumeLayout(false);
        }
    }
}
