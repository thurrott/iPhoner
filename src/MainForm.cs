using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace iPhoner
{
    internal sealed class MainForm : Form
    {
        private float _dpiScale = 1.0F;

        private TableLayoutPanel _devLayout;
        private ComboBox _deviceCombo;
        private Button _refreshDevicesBtn;
        private Button _scanBtn;
        private Label _tipLabel;

        private Button _selectAllBtn;
        private Button _selectNoneBtn;
        private Button _selectThisYearBtn;
        private Button _selectLastYearBtn;
        private Label _selectionSummaryLabel;
        private DoubleBufferedListView _yearsListView;

        private TextBox _destTextBox;
        private Button _browseBtn;
        private Button _openDestBtn;
        private CheckBox _photosCheck;
        private CheckBox _videosCheck;
        private CheckBox _sidecarsCheck;
        private ComboBox _layoutCombo;
        private CheckBox _skipExistingCheck;
        private CheckBox _preserveDatesCheck;

        private Button _copyBtn;
        private Button _cancelBtn;
        private ProgressBar _progressBar;
        private Label _statusLabel;
        private TextBox _logBox;

        private List<DeviceInfo> _devices = new List<DeviceInfo>();
        private WpdDeviceClient _client;
        private ScanResult _lastScan;
        private List<YearSummary> _yearSummaries = new List<YearSummary>();
        private CancellationTokenSource _cts;
        private bool _isBusy;
        private bool _suppressCheckEvents;

        public MainForm()
        {
            using (Graphics g = CreateGraphics())
            {
                _dpiScale = Math.Max(1.0F, g.DpiX / 96.0F);
            }

            SuspendLayout();

            AutoScaleMode = AutoScaleMode.Dpi;
            Text = "iPhoner - Fast USB iPhone Photo Copier";
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Segoe UI", 9.5F, FontStyle.Regular);
            BackColor = Color.FromArgb(247, 248, 250);

            BuildLayout();
            ApplyInitialWindowSizing();

            ResumeLayout(true);

            Load += MainForm_Load;
            Shown += MainForm_Shown;
            SizeChanged += delegate
            {
                UpdateWrappingAndColumns();
            };
            FormClosing += MainForm_FormClosing;
        }

        private int S(int pxAt96Dpi)
        {
            return (int)Math.Round(pxAt96Dpi * _dpiScale);
        }

        private Padding SPad(int all)
        {
            int v = S(all);
            return new Padding(v);
        }

        private Padding SPad(int left, int top, int right, int bottom)
        {
            return new Padding(S(left), S(top), S(right), S(bottom));
        }

        private void ApplyInitialWindowSizing()
        {
            Rectangle workArea = Screen.FromPoint(Cursor.Position).WorkingArea;
            int desiredW = S(940);
            int desiredH = S(740);
            int minW = Math.Min(S(740), workArea.Width - S(40));
            int minH = Math.Min(S(560), workArea.Height - S(40));

            int maxW = (int)(workArea.Width * 0.92);
            int maxH = (int)(workArea.Height * 0.92);

            MinimumSize = new Size(Math.Max(520, minW), Math.Max(440, minH));
            Size = new Size(
                Math.Max(MinimumSize.Width, Math.Min(desiredW, maxW)),
                Math.Max(MinimumSize.Height, Math.Min(desiredH, maxH)));
        }

        private void BuildLayout()
        {
            TableLayoutPanel root = new TableLayoutPanel();
            root.Dock = DockStyle.Fill;
            root.Padding = SPad(12);
            root.ColumnCount = 1;
            root.RowCount = 5;
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));     // 1. Device bar + tip
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 76F)); // 2. Years list
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));     // 3. Destination & options
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));     // 4. Action buttons & progress
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 24F)); // 5. Activity log
            Controls.Add(root);

            // =================================================================
            // 1. Connect iPhone (USB)
            // =================================================================
            GroupBox deviceGroup = CreateSectionGroup("1. Connect iPhone (USB)", true);
            root.Controls.Add(deviceGroup, 0, 0);

            _devLayout = new TableLayoutPanel();
            _devLayout.Dock = DockStyle.Top;
            _devLayout.AutoSize = true;
            _devLayout.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            _devLayout.ColumnCount = 4;
            _devLayout.RowCount = 2;
            _devLayout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            _devLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            _devLayout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            _devLayout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            _devLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            _devLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            deviceGroup.Controls.Add(_devLayout);

            Label devLabel = new Label();
            devLabel.Text = "Device:";
            devLabel.AutoSize = true;
            devLabel.Anchor = AnchorStyles.Left;
            devLabel.Margin = SPad(0, 4, 8, 4);
            _devLayout.Controls.Add(devLabel, 0, 0);

            _deviceCombo = new ComboBox();
            _deviceCombo.DropDownStyle = ComboBoxStyle.DropDownList;
            _deviceCombo.Dock = DockStyle.Fill;
            _deviceCombo.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            _deviceCombo.Margin = SPad(0, 2, 8, 4);
            _devLayout.Controls.Add(_deviceCombo, 1, 0);

            _refreshDevicesBtn = CreateActionButton("Refresh", 86, 30, false, Color.Empty);
            _refreshDevicesBtn.Margin = SPad(0, 1, 6, 4);
            _refreshDevicesBtn.Click += delegate { RefreshDevices(); };
            _devLayout.Controls.Add(_refreshDevicesBtn, 2, 0);

            _scanBtn = CreateActionButton("Scan iPhone", 118, 30, true, Color.FromArgb(0, 103, 192));
            _scanBtn.EnabledChanged += delegate { UpdateAccentButtonVisual(_scanBtn, Color.FromArgb(0, 103, 192)); };
            _scanBtn.Margin = SPad(0, 1, 0, 4);
            _scanBtn.Click += ScanBtn_Click;
            _devLayout.Controls.Add(_scanBtn, 3, 0);

            _tipLabel = new Label();
            _tipLabel.Text = "Tip: Unlock your iPhone and tap 'Trust'. For fastest USB speed, set iPhone Settings > Photos > Transfer to Mac or PC > Keep Originals.";
            _tipLabel.ForeColor = Color.FromArgb(80, 90, 100);
            _tipLabel.Font = new Font("Segoe UI", 8.5F, FontStyle.Regular);
            _tipLabel.AutoSize = true;
            _tipLabel.Margin = SPad(0, 4, 0, 0);
            _devLayout.Controls.Add(_tipLabel, 0, 1);
            _devLayout.SetColumnSpan(_tipLabel, 4);

            // =================================================================
            // 2. Choose Years to Copy
            // =================================================================
            GroupBox yearsGroup = CreateSectionGroup("2. Choose Years to Copy", false);
            yearsGroup.Margin = SPad(0, 8, 0, 0);
            root.Controls.Add(yearsGroup, 0, 1);

            TableLayoutPanel yearsLayout = new TableLayoutPanel();
            yearsLayout.Dock = DockStyle.Fill;
            yearsLayout.ColumnCount = 1;
            yearsLayout.RowCount = 3;
            yearsLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            yearsLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            yearsLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            yearsLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            yearsGroup.Controls.Add(yearsLayout);

            FlowLayoutPanel yearToolbar = new FlowLayoutPanel();
            yearToolbar.Dock = DockStyle.Top;
            yearToolbar.AutoSize = true;
            yearToolbar.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            yearToolbar.WrapContents = true;
            yearToolbar.Margin = SPad(0, 0, 0, 4);
            yearsLayout.Controls.Add(yearToolbar, 0, 0);

            _selectAllBtn = CreateSmallButton("Select All", delegate { SetYearChecks(delegate(YearSummary y) { return true; }); });
            _selectNoneBtn = CreateSmallButton("Select None", delegate { SetYearChecks(delegate(YearSummary y) { return false; }); });
            _selectThisYearBtn = CreateSmallButton(DateTime.Now.Year.ToString(), delegate
            {
                int thisYear = DateTime.Now.Year;
                SetYearChecks(delegate(YearSummary y) { return y.Year == thisYear; });
            });
            _selectLastYearBtn = CreateSmallButton((DateTime.Now.Year - 1).ToString(), delegate
            {
                int lastYear = DateTime.Now.Year - 1;
                SetYearChecks(delegate(YearSummary y) { return y.Year == lastYear; });
            });

            yearToolbar.Controls.Add(_selectAllBtn);
            yearToolbar.Controls.Add(_selectNoneBtn);
            yearToolbar.Controls.Add(_selectThisYearBtn);
            yearToolbar.Controls.Add(_selectLastYearBtn);

            _selectionSummaryLabel = new Label();
            _selectionSummaryLabel.AutoSize = true;
            _selectionSummaryLabel.Dock = DockStyle.Top;
            _selectionSummaryLabel.Font = new Font("Segoe UI", 9.25F, FontStyle.Bold);
            _selectionSummaryLabel.ForeColor = Color.FromArgb(0, 90, 158);
            _selectionSummaryLabel.Margin = SPad(2, 2, 0, 6);
            _selectionSummaryLabel.Text = "Click 'Scan iPhone' above to examine photos by year.";
            yearsLayout.Controls.Add(_selectionSummaryLabel, 0, 1);

            _yearsListView = new DoubleBufferedListView();
            _yearsListView.Dock = DockStyle.Fill;
            _yearsListView.MinimumSize = new Size(S(300), S(120));
            _yearsListView.View = View.Details;
            _yearsListView.CheckBoxes = true;
            _yearsListView.FullRowSelect = true;
            _yearsListView.GridLines = true;
            _yearsListView.HideSelection = false;
            _yearsListView.Columns.Add("Year", S(150), HorizontalAlignment.Left);
            _yearsListView.Columns.Add("Photos", S(120), HorizontalAlignment.Right);
            _yearsListView.Columns.Add("Videos", S(120), HorizontalAlignment.Right);
            _yearsListView.Columns.Add("Sidecars (.AAE)", S(140), HorizontalAlignment.Right);
            _yearsListView.Columns.Add("Matching Size", S(170), HorizontalAlignment.Right);
            _yearsListView.ItemChecked += delegate
            {
                if (!_suppressCheckEvents) UpdateSelectionSummary();
            };
            _yearsListView.SizeChanged += delegate { ResizeYearColumns(); };
            yearsLayout.Controls.Add(_yearsListView, 0, 2);

            // =================================================================
            // 3. Destination & Options
            // =================================================================
            GroupBox optGroup = CreateSectionGroup("3. Destination && Options", true);
            optGroup.Margin = SPad(0, 8, 0, 0);
            root.Controls.Add(optGroup, 0, 2);

            TableLayoutPanel optLayout = new TableLayoutPanel();
            optLayout.Dock = DockStyle.Top;
            optLayout.AutoSize = true;
            optLayout.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            optLayout.ColumnCount = 4;
            optLayout.RowCount = 4;
            optLayout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            optLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            optLayout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            optLayout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            optLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            optLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            optLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            optLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            optGroup.Controls.Add(optLayout);

            // Row 0: Destination folder
            Label destLbl = new Label();
            destLbl.Text = "Copy to folder:";
            destLbl.AutoSize = true;
            destLbl.Anchor = AnchorStyles.Left;
            destLbl.Margin = SPad(0, 4, 8, 6);
            optLayout.Controls.Add(destLbl, 0, 0);

            string defaultDest = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
                "iPhone Photos");
            _destTextBox = new TextBox();
            _destTextBox.Text = defaultDest;
            _destTextBox.Dock = DockStyle.Fill;
            _destTextBox.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            _destTextBox.Margin = SPad(0, 2, 8, 6);
            optLayout.Controls.Add(_destTextBox, 1, 0);

            _browseBtn = CreateActionButton("Browse...", 88, 28, false, Color.Empty);
            _browseBtn.Margin = SPad(0, 1, 6, 6);
            _browseBtn.Click += BrowseBtn_Click;
            optLayout.Controls.Add(_browseBtn, 2, 0);

            _openDestBtn = CreateActionButton("Open", 72, 28, false, Color.Empty);
            _openDestBtn.Margin = SPad(0, 1, 0, 6);
            _openDestBtn.Click += OpenDestBtn_Click;
            optLayout.Controls.Add(_openDestBtn, 3, 0);

            // Row 1: Media types (wrapping FlowLayoutPanel)
            Label includeLbl = new Label();
            includeLbl.Text = "Include:";
            includeLbl.AutoSize = true;
            includeLbl.Anchor = AnchorStyles.Left;
            includeLbl.Margin = SPad(0, 4, 8, 4);
            optLayout.Controls.Add(includeLbl, 0, 1);

            FlowLayoutPanel mediaPanel = new FlowLayoutPanel();
            mediaPanel.Dock = DockStyle.Fill;
            mediaPanel.AutoSize = true;
            mediaPanel.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            mediaPanel.WrapContents = true;
            mediaPanel.Margin = SPad(0, 2, 0, 4);
            optLayout.Controls.Add(mediaPanel, 1, 1);
            optLayout.SetColumnSpan(mediaPanel, 3);

            _photosCheck = new CheckBox();
            _photosCheck.Text = "Photos (HEIC, JPG, PNG, RAW)";
            _photosCheck.AutoSize = true;
            _photosCheck.Checked = true;
            _photosCheck.Margin = SPad(0, 2, 18, 2);
            _photosCheck.CheckedChanged += delegate { RefreshYearSizesAndSummary(); };

            _videosCheck = new CheckBox();
            _videosCheck.Text = "Videos (MOV, MP4)";
            _videosCheck.AutoSize = true;
            _videosCheck.Checked = false;
            _videosCheck.Margin = SPad(0, 2, 18, 2);
            _videosCheck.CheckedChanged += delegate { RefreshYearSizesAndSummary(); };

            _sidecarsCheck = new CheckBox();
            _sidecarsCheck.Text = "Edit Sidecars (.AAE, .XMP)";
            _sidecarsCheck.AutoSize = true;
            _sidecarsCheck.Checked = false;
            _sidecarsCheck.Margin = SPad(0, 2, 0, 2);
            _sidecarsCheck.CheckedChanged += delegate { RefreshYearSizesAndSummary(); };

            mediaPanel.Controls.Add(_photosCheck);
            mediaPanel.Controls.Add(_videosCheck);
            mediaPanel.Controls.Add(_sidecarsCheck);

            // Row 2: Folder organization dropdown
            Label layoutLbl = new Label();
            layoutLbl.Text = "Organization:";
            layoutLbl.AutoSize = true;
            layoutLbl.Anchor = AnchorStyles.Left;
            layoutLbl.Margin = SPad(0, 5, 8, 4);
            optLayout.Controls.Add(layoutLbl, 0, 2);

            _layoutCombo = new ComboBox();
            _layoutCombo.DropDownStyle = ComboBoxStyle.DropDownList;
            _layoutCombo.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            _layoutCombo.Width = S(320);
            _layoutCombo.Items.Add("Year subfolders (2024\\IMG_1234.HEIC)");
            _layoutCombo.Items.Add("Year & Month (2024\\2024-06\\IMG_1234.HEIC)");
            _layoutCombo.Items.Add("Flat folder (all files in destination folder)");
            _layoutCombo.Items.Add("Preserve iPhone folders (Internal Storage\\...)");
            _layoutCombo.SelectedIndex = 0;
            _layoutCombo.Margin = SPad(0, 2, 8, 4);
            FitComboDropDownWidth(_layoutCombo);
            optLayout.Controls.Add(_layoutCombo, 1, 2);
            optLayout.SetColumnSpan(_layoutCombo, 3);

            // Row 3: Behavior checkboxes on their own clean wrapping row
            Label optionsLbl = new Label();
            optionsLbl.Text = "Transfer:";
            optionsLbl.AutoSize = true;
            optionsLbl.Anchor = AnchorStyles.Left;
            optionsLbl.Margin = SPad(0, 4, 8, 2);
            optLayout.Controls.Add(optionsLbl, 0, 3);

            FlowLayoutPanel behaviorPanel = new FlowLayoutPanel();
            behaviorPanel.Dock = DockStyle.Fill;
            behaviorPanel.AutoSize = true;
            behaviorPanel.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            behaviorPanel.WrapContents = true;
            behaviorPanel.Margin = SPad(0, 2, 0, 0);
            optLayout.Controls.Add(behaviorPanel, 1, 3);
            optLayout.SetColumnSpan(behaviorPanel, 3);

            _skipExistingCheck = new CheckBox();
            _skipExistingCheck.Text = "Skip already copied files (fast resume)";
            _skipExistingCheck.AutoSize = true;
            _skipExistingCheck.Checked = true;
            _skipExistingCheck.Margin = SPad(0, 2, 18, 2);

            _preserveDatesCheck = new CheckBox();
            _preserveDatesCheck.Text = "Preserve original photo dates";
            _preserveDatesCheck.AutoSize = true;
            _preserveDatesCheck.Checked = true;
            _preserveDatesCheck.Margin = SPad(0, 2, 0, 2);

            behaviorPanel.Controls.Add(_skipExistingCheck);
            behaviorPanel.Controls.Add(_preserveDatesCheck);

            // =================================================================
            // 4. Action & Progress
            // =================================================================
            TableLayoutPanel actionPanel = new TableLayoutPanel();
            actionPanel.Dock = DockStyle.Top;
            actionPanel.AutoSize = true;
            actionPanel.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            actionPanel.ColumnCount = 3;
            actionPanel.RowCount = 2;
            actionPanel.Margin = SPad(0, 10, 0, 6);
            actionPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            actionPanel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            actionPanel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            actionPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            actionPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.Controls.Add(actionPanel, 0, 3);

            _statusLabel = new Label();
            _statusLabel.Text = "Ready.";
            _statusLabel.AutoEllipsis = true;
            _statusLabel.Dock = DockStyle.Fill;
            _statusLabel.TextAlign = ContentAlignment.MiddleLeft;
            _statusLabel.Margin = SPad(2, 0, 10, 6);
            actionPanel.Controls.Add(_statusLabel, 0, 0);

            _cancelBtn = CreateActionButton("Cancel", 92, 34, false, Color.Empty);
            _cancelBtn.Enabled = false;
            _cancelBtn.Margin = SPad(0, 0, 8, 6);
            _cancelBtn.Click += CancelBtn_Click;
            actionPanel.Controls.Add(_cancelBtn, 1, 0);

            _copyBtn = CreateActionButton("Copy Selected Photos", 185, 34, true, Color.FromArgb(16, 124, 16));
            _copyBtn.Font = new Font("Segoe UI", 9.5F, FontStyle.Bold);
            _copyBtn.EnabledChanged += delegate { UpdateAccentButtonVisual(_copyBtn, Color.FromArgb(16, 124, 16)); };
            _copyBtn.Enabled = false;
            UpdateAccentButtonVisual(_copyBtn, Color.FromArgb(16, 124, 16));
            _copyBtn.Margin = SPad(0, 0, 0, 6);
            _copyBtn.Click += CopyBtn_Click;
            actionPanel.Controls.Add(_copyBtn, 2, 0);

            _progressBar = new ProgressBar();
            _progressBar.Dock = DockStyle.Fill;
            _progressBar.Height = S(20);
            _progressBar.Minimum = 0;
            _progressBar.Maximum = 1000;
            actionPanel.Controls.Add(_progressBar, 0, 1);
            actionPanel.SetColumnSpan(_progressBar, 3);

            // =================================================================
            // 5. Activity Log
            // =================================================================
            _logBox = new TextBox();
            _logBox.Multiline = true;
            _logBox.ReadOnly = true;
            _logBox.ScrollBars = ScrollBars.Vertical;
            _logBox.Dock = DockStyle.Fill;
            _logBox.MinimumSize = new Size(S(200), S(70));
            _logBox.Font = new Font("Consolas", 8.75F, FontStyle.Regular);
            _logBox.BackColor = Color.White;
            root.Controls.Add(_logBox, 0, 4);
        }

        private GroupBox CreateSectionGroup(string title, bool autoSize)
        {
            GroupBox grp = new GroupBox();
            grp.Text = title;
            grp.Dock = DockStyle.Fill;
            grp.Padding = SPad(10, 6, 10, 8);
            if (autoSize)
            {
                grp.AutoSize = true;
                grp.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            }
            return grp;
        }

        private Button CreateActionButton(string text, int minWidth96, int minHeight96, bool primaryAccent, Color accentColor)
        {
            Button btn = new Button();
            btn.Text = text;
            btn.AutoSize = true;
            btn.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            btn.MinimumSize = new Size(S(minWidth96), S(minHeight96));
            btn.Padding = SPad(10, 3, 10, 3);
            if (primaryAccent)
            {
                btn.BackColor = accentColor;
                btn.ForeColor = Color.White;
                btn.FlatStyle = FlatStyle.Flat;
                btn.FlatAppearance.BorderSize = 0;
            }
            return btn;
        }

        private static void UpdateAccentButtonVisual(Button btn, Color enabledBackColor)
        {
            if (btn.Enabled)
            {
                btn.BackColor = enabledBackColor;
                btn.ForeColor = Color.White;
            }
            else
            {
                btn.BackColor = Color.FromArgb(204, 210, 218);
                btn.ForeColor = Color.FromArgb(96, 104, 114);
            }
        }

        private Button CreateSmallButton(string text, EventHandler onClick)
        {
            Button btn = new Button();
            btn.Text = text;
            btn.AutoSize = true;
            btn.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            btn.MinimumSize = new Size(S(74), S(28));
            btn.Padding = SPad(10, 2, 10, 2);
            btn.Margin = SPad(0, 0, 6, 4);
            btn.Click += onClick;
            return btn;
        }

        private void FitComboDropDownWidth(ComboBox combo)
        {
            int maxWidth = combo.Width;
            for (int i = 0; i < combo.Items.Count; i++)
            {
                string itemText = combo.GetItemText(combo.Items[i]);
                Size sz = TextRenderer.MeasureText(itemText, combo.Font);
                int needed = sz.Width + SystemInformation.VerticalScrollBarWidth + S(20);
                if (needed > maxWidth) maxWidth = needed;
            }
            combo.DropDownWidth = maxWidth;
        }

        private void UpdateWrappingAndColumns()
        {
            if (_tipLabel != null && _devLayout != null && _devLayout.ClientSize.Width > S(100))
            {
                _tipLabel.MaximumSize = new Size(_devLayout.ClientSize.Width - S(6), 0);
            }
            ResizeYearColumns();
        }

        private void ResizeYearColumns()
        {
            if (_yearsListView == null || _yearsListView.Columns.Count < 5) return;
            int avail = _yearsListView.ClientSize.Width - S(4);
            if (avail < S(240)) return;

            int c0 = (int)(avail * 0.24);
            int c1 = (int)(avail * 0.17);
            int c2 = (int)(avail * 0.17);
            int c3 = (int)(avail * 0.19);
            int c4 = Math.Max(S(80), avail - c0 - c1 - c2 - c3);

            _yearsListView.Columns[0].Width = c0;
            _yearsListView.Columns[1].Width = c1;
            _yearsListView.Columns[2].Width = c2;
            _yearsListView.Columns[3].Width = c3;
            _yearsListView.Columns[4].Width = c4;
        }

        private void MainForm_Load(object sender, EventArgs e)
        {
            RefreshDevices();
            UpdateWrappingAndColumns();
        }

        private void MainForm_Shown(object sender, EventArgs e)
        {
            UpdateWrappingAndColumns();
        }

        private void MainForm_FormClosing(object sender, FormClosingEventArgs e)
        {
            if (_cts != null)
            {
                try { _cts.Cancel(); } catch { }
            }
            DisposeClient();
        }

        private void RefreshDevices()
        {
            if (_isBusy) return;
            try
            {
                _devices = WpdDeviceClient.EnumerateDevices();
                _deviceCombo.Items.Clear();
                if (_devices.Count == 0)
                {
                    _deviceCombo.Items.Add("(No iPhone or portable device detected - plug in USB & click Refresh)");
                    _deviceCombo.SelectedIndex = 0;
                    _scanBtn.Enabled = false;
                    AppendLog("No portable devices found. Connect your iPhone over USB, unlock it, tap Trust, and click Refresh.");
                }
                else
                {
                    for (int i = 0; i < _devices.Count; i++)
                    {
                        _deviceCombo.Items.Add(_devices[i]);
                    }
                    _deviceCombo.SelectedIndex = 0;
                    _scanBtn.Enabled = true;
                    AppendLog(string.Format("Found {0} portable device(s). Selected: {1}",
                        _devices.Count, _devices[0].DisplayLabel));
                }
                FitComboDropDownWidth(_deviceCombo);
            }
            catch (Exception ex)
            {
                AppendLog("Error enumerating USB devices: " + ex.Message);
            }
        }

        private void ScanBtn_Click(object sender, EventArgs e)
        {
            if (_isBusy) return;
            DeviceInfo selected = _deviceCombo.SelectedItem as DeviceInfo;
            if (selected == null)
            {
                MessageBox.Show(this, "Please connect an iPhone and click Refresh first.", "No Device Selected",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            SetBusyState(true, true);
            _yearsListView.Items.Clear();
            _yearSummaries.Clear();
            _lastScan = null;
            _selectionSummaryLabel.Text = "Scanning device...";
            _statusLabel.Text = "Connecting to " + selected.DisplayLabel + "...";
            AppendLog("Scanning " + selected.DisplayLabel + "...");

            _cts = new CancellationTokenSource();
            CancellationToken token = _cts.Token;

            Task.Factory.StartNew(delegate
            {
                WpdDeviceClient client = new WpdDeviceClient();
                try
                {
                    client.Open(selected);
                    ScanResult scan = client.ScanAllMedia(token, delegate(ScanProgress p)
                    {
                        BeginInvoke((Action)delegate
                        {
                            _statusLabel.Text = string.Format(
                                "Scanning {0} - {1:N0} folders, {2:N0} objects, {3:N0} media items found...",
                                p.CurrentFolder, p.FoldersScanned, p.ObjectsExamined, p.MediaFound);
                        });
                    });

                    BeginInvoke((Action)delegate
                    {
                        DisposeClient();
                        _client = client;
                        _lastScan = scan;
                        PopulateYears(scan);
                        SetBusyState(false, false);

                        string mode = scan.UsedBulkProperties ? "bulk WPD" : "standard WPD";
                        string summary = string.Format(
                            "Scan complete in {0:0.0}s ({1}): found {2:N0} media item(s) across {3:N0} folder(s).",
                            scan.Elapsed.TotalSeconds, mode, scan.Items.Count, scan.TotalFoldersScanned);
                        _statusLabel.Text = summary;
                        AppendLog(summary);

                        for (int i = 0; i < scan.Warnings.Count; i++)
                        {
                            AppendLog("NOTE: " + scan.Warnings[i]);
                        }
                    });
                }
                catch (OperationCanceledException)
                {
                    client.Dispose();
                    BeginInvoke((Action)delegate
                    {
                        SetBusyState(false, false);
                        _statusLabel.Text = "Scan cancelled.";
                        _selectionSummaryLabel.Text = "Scan cancelled.";
                        AppendLog("Scan cancelled by user.");
                    });
                }
                catch (Exception ex)
                {
                    client.Dispose();
                    BeginInvoke((Action)delegate
                    {
                        SetBusyState(false, false);
                        _statusLabel.Text = "Scan failed: " + ex.Message;
                        _selectionSummaryLabel.Text = "Scan failed.";
                        AppendLog("ERROR scanning device: " + ex.Message);
                        MessageBox.Show(this,
                            "Could not scan the device:\r\n\r\n" + ex.Message +
                            "\r\n\r\nMake sure the iPhone is unlocked and you tapped 'Trust' on its screen.",
                            "Scan Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    });
                }
            }, TaskCreationOptions.LongRunning);
        }

        private void PopulateYears(ScanResult scan)
        {
            _yearSummaries = MediaClassifier.BuildYearSummaries(scan.Items);
            _suppressCheckEvents = true;
            _yearsListView.BeginUpdate();
            try
            {
                _yearsListView.Items.Clear();
                bool p = _photosCheck.Checked;
                bool v = _videosCheck.Checked;
                bool s = _sidecarsCheck.Checked;

                for (int i = 0; i < _yearSummaries.Count; i++)
                {
                    YearSummary y = _yearSummaries[i];
                    ListViewItem row = new ListViewItem(y.YearLabel);
                    row.SubItems.Add(y.PhotoCount.ToString("N0"));
                    row.SubItems.Add(y.VideoCount.ToString("N0"));
                    row.SubItems.Add(y.SidecarCount.ToString("N0"));
                    row.SubItems.Add(FormatHelpers.FormatBytes(y.GetBytes(p, v, s)));
                    row.Tag = y;
                    row.Checked = true;
                    _yearsListView.Items.Add(row);
                }
            }
            finally
            {
                _yearsListView.EndUpdate();
                _suppressCheckEvents = false;
            }
            ResizeYearColumns();
            UpdateSelectionSummary();
        }

        private void RefreshYearSizesAndSummary()
        {
            if (_yearsListView.Items.Count > 0)
            {
                bool p = _photosCheck.Checked;
                bool v = _videosCheck.Checked;
                bool s = _sidecarsCheck.Checked;
                _yearsListView.BeginUpdate();
                try
                {
                    for (int i = 0; i < _yearsListView.Items.Count; i++)
                    {
                        ListViewItem row = _yearsListView.Items[i];
                        YearSummary y = row.Tag as YearSummary;
                        if (y != null)
                        {
                            row.SubItems[4].Text = FormatHelpers.FormatBytes(y.GetBytes(p, v, s));
                        }
                    }
                }
                finally
                {
                    _yearsListView.EndUpdate();
                }
            }
            UpdateSelectionSummary();
        }

        private void SetYearChecks(Func<YearSummary, bool> predicate)
        {
            if (_isBusy || _yearsListView.Items.Count == 0) return;
            _suppressCheckEvents = true;
            _yearsListView.BeginUpdate();
            try
            {
                for (int i = 0; i < _yearsListView.Items.Count; i++)
                {
                    YearSummary y = _yearsListView.Items[i].Tag as YearSummary;
                    if (y != null)
                    {
                        _yearsListView.Items[i].Checked = predicate(y);
                    }
                }
            }
            finally
            {
                _yearsListView.EndUpdate();
                _suppressCheckEvents = false;
            }
            UpdateSelectionSummary();
        }

        private void UpdateSelectionSummary()
        {
            if (_lastScan == null || _yearSummaries.Count == 0)
            {
                _copyBtn.Enabled = false;
                return;
            }

            bool p = _photosCheck.Checked;
            bool v = _videosCheck.Checked;
            bool s = _sidecarsCheck.Checked;

            int count = 0;
            long bytes = 0;
            int selectedYearCount = 0;

            for (int i = 0; i < _yearsListView.Items.Count; i++)
            {
                if (_yearsListView.Items[i].Checked)
                {
                    YearSummary y = _yearsListView.Items[i].Tag as YearSummary;
                    if (y != null)
                    {
                        selectedYearCount++;
                        count += y.GetCount(p, v, s);
                        bytes += y.GetBytes(p, v, s);
                    }
                }
            }

            if (count == 0)
            {
                _selectionSummaryLabel.Text = "No matching files selected.";
                _copyBtn.Enabled = false;
            }
            else
            {
                _selectionSummaryLabel.Text = string.Format(
                    "Selected: {0:N0} file(s) across {1} year(s) ({2})",
                    count, selectedYearCount, FormatHelpers.FormatBytes(bytes));
                _copyBtn.Enabled = !_isBusy;
            }
        }

        private CopyOptions BuildCopyOptionsFromUi()
        {
            CopyOptions opts = new CopyOptions();
            opts.DestinationRoot = _destTextBox.Text.Trim();
            opts.IncludePhotos = _photosCheck.Checked;
            opts.IncludeVideos = _videosCheck.Checked;
            opts.IncludeSidecars = _sidecarsCheck.Checked;
            opts.SkipExisting = _skipExistingCheck.Checked;
            opts.PreserveTimestamps = _preserveDatesCheck.Checked;

            switch (_layoutCombo.SelectedIndex)
            {
                case 1: opts.Layout = FolderLayout.ByYearMonth; break;
                case 2: opts.Layout = FolderLayout.Flat; break;
                case 3: opts.Layout = FolderLayout.PreserveDeviceFolders; break;
                default: opts.Layout = FolderLayout.ByYear; break;
            }

            for (int i = 0; i < _yearsListView.Items.Count; i++)
            {
                if (_yearsListView.Items[i].Checked)
                {
                    YearSummary y = _yearsListView.Items[i].Tag as YearSummary;
                    if (y != null)
                    {
                        opts.SelectedYears.Add(y.Year);
                    }
                }
            }

            return opts;
        }

        private void CopyBtn_Click(object sender, EventArgs e)
        {
            if (_isBusy || _lastScan == null || _client == null) return;

            CopyOptions opts = BuildCopyOptionsFromUi();
            if (string.IsNullOrWhiteSpace(opts.DestinationRoot))
            {
                MessageBox.Show(this, "Please choose a destination folder.", "Destination Required",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            if (opts.SelectedYears.Count == 0)
            {
                MessageBox.Show(this, "Please check at least one year to copy.", "No Years Selected",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            List<MediaItem> matching = MediaClassifier.FilterItems(_lastScan.Items, opts);
            if (matching.Count == 0)
            {
                MessageBox.Show(this, "No files match the selected years and media types.", "Nothing to Copy",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            SetBusyState(true, false);
            _progressBar.Value = 0;
            AppendLog(string.Format("Starting copy of {0:N0} file(s) to {1}...",
                matching.Count, opts.DestinationRoot));

            _cts = new CancellationTokenSource();
            CancellationToken token = _cts.Token;
            WpdDeviceClient activeClient = _client;

            Task.Factory.StartNew(delegate
            {
                try
                {
                    FastPhotoCopier copier = new FastPhotoCopier();
                    CopyResult res = copier.CopyItems(
                        activeClient,
                        matching,
                        opts,
                        token,
                        delegate(CopyProgress prog)
                        {
                            BeginInvoke((Action)delegate
                            {
                                double frac = prog.TotalBytes > 0
                                    ? (double)prog.CompletedBytes / prog.TotalBytes
                                    : (prog.TotalFiles > 0 ? (double)prog.ProcessedFiles / prog.TotalFiles : 0.0);
                                int barVal = (int)Math.Max(0, Math.Min(1000, Math.Round(frac * 1000.0)));
                                _progressBar.Value = barVal;

                                string etaPart = prog.EstimatedRemaining.HasValue
                                    ? " - ETA " + FormatHelpers.FormatDuration(prog.EstimatedRemaining.Value)
                                    : string.Empty;

                                _statusLabel.Text = string.Format(
                                    "{0} - {1:N0}/{2:N0} ({3:0}%) - {4}{5}",
                                    prog.CurrentFileName,
                                    prog.ProcessedFiles,
                                    prog.TotalFiles,
                                    frac * 100.0,
                                    FormatHelpers.FormatSpeed(prog.BytesPerSecond),
                                    etaPart);
                            });
                        },
                        delegate(string msg)
                        {
                            BeginInvoke((Action)delegate { AppendLog(msg); });
                        });

                    BeginInvoke((Action)delegate
                    {
                        SetBusyState(false, false);
                        double avgSpeed = res.Elapsed.TotalSeconds > 0.05
                            ? res.TransferredBytes / res.Elapsed.TotalSeconds
                            : 0.0;

                        string summary = string.Format(
                            "{0}: {1:N0} copied ({2}), {3:N0} skipped, {4:N0} failed in {5} (avg {6}).",
                            res.Cancelled ? "Copy cancelled" : "Copy complete",
                            res.CopiedFiles,
                            FormatHelpers.FormatBytes(res.TransferredBytes),
                            res.SkippedFiles,
                            res.FailedFiles,
                            FormatHelpers.FormatDuration(res.Elapsed),
                            FormatHelpers.FormatSpeed(avgSpeed));

                        _statusLabel.Text = summary;
                        AppendLog(summary);
                    });
                }
                catch (Exception ex)
                {
                    BeginInvoke((Action)delegate
                    {
                        SetBusyState(false, false);
                        _statusLabel.Text = "Copy failed: " + ex.Message;
                        AppendLog("ERROR during copy: " + ex.Message);
                        MessageBox.Show(this, "Copy failed:\r\n\r\n" + ex.Message,
                            "Copy Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    });
                }
            }, TaskCreationOptions.LongRunning);
        }

        private void CancelBtn_Click(object sender, EventArgs e)
        {
            if (_cts != null)
            {
                _cancelBtn.Enabled = false;
                _statusLabel.Text = "Cancelling...";
                try { _cts.Cancel(); } catch { }
            }
        }

        private void BrowseBtn_Click(object sender, EventArgs e)
        {
            using (FolderBrowserDialog dlg = new FolderBrowserDialog())
            {
                dlg.Description = "Choose destination folder for copied iPhone photos";
                if (!string.IsNullOrWhiteSpace(_destTextBox.Text) && Directory.Exists(_destTextBox.Text))
                {
                    dlg.SelectedPath = _destTextBox.Text;
                }
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    _destTextBox.Text = dlg.SelectedPath;
                }
            }
        }

        private void OpenDestBtn_Click(object sender, EventArgs e)
        {
            string dir = _destTextBox.Text.Trim();
            if (string.IsNullOrEmpty(dir)) return;
            try
            {
                if (!Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }
                Process.Start("explorer.exe", "\"" + dir + "\"");
            }
            catch (Exception ex)
            {
                AppendLog("Could not open folder: " + ex.Message);
            }
        }

        private void SetBusyState(bool busy, bool marquee)
        {
            _isBusy = busy;
            _deviceCombo.Enabled = !busy;
            _refreshDevicesBtn.Enabled = !busy;
            _scanBtn.Enabled = !busy && _devices.Count > 0;
            _yearsListView.Enabled = !busy;
            _selectAllBtn.Enabled = !busy;
            _selectNoneBtn.Enabled = !busy;
            _selectThisYearBtn.Enabled = !busy;
            _selectLastYearBtn.Enabled = !busy;
            _destTextBox.Enabled = !busy;
            _browseBtn.Enabled = !busy;
            _photosCheck.Enabled = !busy;
            _videosCheck.Enabled = !busy;
            _sidecarsCheck.Enabled = !busy;
            _layoutCombo.Enabled = !busy;
            _skipExistingCheck.Enabled = !busy;
            _preserveDatesCheck.Enabled = !busy;
            _cancelBtn.Enabled = busy;
            _copyBtn.Enabled = !busy && _lastScan != null && _yearSummaries.Count > 0;

            if (busy && marquee)
            {
                _progressBar.Style = ProgressBarStyle.Marquee;
                _progressBar.MarqueeAnimationSpeed = 25;
            }
            else
            {
                _progressBar.Style = ProgressBarStyle.Continuous;
            }

            if (!busy)
            {
                if (_cts != null)
                {
                    _cts.Dispose();
                    _cts = null;
                }
                UpdateSelectionSummary();
            }
        }

        private void AppendLog(string message)
        {
            string line = string.Format("[{0:HH:mm:ss}] {1}{2}", DateTime.Now, message, Environment.NewLine);
            _logBox.AppendText(line);
        }

        private void DisposeClient()
        {
            if (_client != null)
            {
                _client.Dispose();
                _client = null;
            }
        }

        private sealed class DoubleBufferedListView : ListView
        {
            public DoubleBufferedListView()
            {
                DoubleBuffered = true;
            }
        }
    }
}
