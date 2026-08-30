namespace SynScanControl
{
    partial class FormMain
    {
        /// <summary>
        /// 必要なデザイナー変数です。
        /// </summary>
        private System.ComponentModel.IContainer components = null;

        /// <summary>
        /// 使用中のリソースをすべてクリーンアップします。
        /// </summary>
        /// <param name="disposing">マネージド リソースを破棄する場合は true を指定し、その他の場合は false を指定します。</param>
        protected override void Dispose(bool disposing)
        {
            if (disposing && (components != null))
            {
                components.Dispose();
            }
            base.Dispose(disposing);
        }

        #region Windows フォーム デザイナーで生成されたコード

        /// <summary>
        /// デザイナー サポートに必要なメソッドです。このメソッドの内容を
        /// コード エディターで変更しないでください。
        /// </summary>
        private void InitializeComponent()
        {
            this.components = new System.ComponentModel.Container();
            this.buttonTest = new System.Windows.Forms.Button();
            this.buttonStart = new System.Windows.Forms.Button();
            this.buttonStop = new System.Windows.Forms.Button();
            this.timer1 = new System.Windows.Forms.Timer(this.components);
            this.buttonAscomTest = new System.Windows.Forms.Button();
            this.buttonSynScan = new System.Windows.Forms.Button();
            this.textBoxSynScanInfo = new System.Windows.Forms.TextBox();
            this.label1 = new System.Windows.Forms.Label();
            this.timer2 = new System.Windows.Forms.Timer(this.components);
            this.pictureBoxSynScan = new System.Windows.Forms.PictureBox();
            this.buttonSlewing = new System.Windows.Forms.Button();
            this.label2 = new System.Windows.Forms.Label();
            this.textBoxUTC = new System.Windows.Forms.TextBox();
            this.textBoxAzimuth = new System.Windows.Forms.TextBox();
            this.label3 = new System.Windows.Forms.Label();
            this.textBoxAltitude = new System.Windows.Forms.TextBox();
            this.label4 = new System.Windows.Forms.Label();
            this.textBoxDeclination = new System.Windows.Forms.TextBox();
            this.label5 = new System.Windows.Forms.Label();
            this.textBoxRightAscension = new System.Windows.Forms.TextBox();
            this.label6 = new System.Windows.Forms.Label();
            this.buttonTracking = new System.Windows.Forms.Button();
            this.buttonUp = new System.Windows.Forms.Button();
            this.buttonDown = new System.Windows.Forms.Button();
            this.buttonLeft = new System.Windows.Forms.Button();
            this.buttonRight = new System.Windows.Forms.Button();
            this.buttonSatelliteTrackerTest = new System.Windows.Forms.Button();
            this.labelSatelliteTracker = new System.Windows.Forms.Label();
            this.buttonSatelliteRight = new System.Windows.Forms.Button();
            this.buttonSatelliteLeft = new System.Windows.Forms.Button();
            this.buttonSatelliteDown = new System.Windows.Forms.Button();
            this.buttonSatelliteUp = new System.Windows.Forms.Button();
            this.buttonatelliteSpeedDown = new System.Windows.Forms.Button();
            this.buttonatelliteSpeedUp = new System.Windows.Forms.Button();
            this.pictureBoxSatelliteTracker = new System.Windows.Forms.PictureBox();
            this.buttonChangeSize = new System.Windows.Forms.Button();
            this.comboBoxChangeSize = new System.Windows.Forms.ComboBox();
            this.trackBarGain = new System.Windows.Forms.TrackBar();
            this.label7 = new System.Windows.Forms.Label();
            this.label8 = new System.Windows.Forms.Label();
            this.label9 = new System.Windows.Forms.Label();
            this.trackBarExposure = new System.Windows.Forms.TrackBar();
            this.label10 = new System.Windows.Forms.Label();
            this.label11 = new System.Windows.Forms.Label();
            this.comboBoxDetector = new System.Windows.Forms.ComboBox();
            this.textBoxExposure = new System.Windows.Forms.TextBox();
            this.textBoxGain = new System.Windows.Forms.TextBox();
            this.labelDriverInfo = new System.Windows.Forms.Label();
            this.buttonWB = new System.Windows.Forms.Button();
            ((System.ComponentModel.ISupportInitialize)(this.pictureBoxSynScan)).BeginInit();
            ((System.ComponentModel.ISupportInitialize)(this.pictureBoxSatelliteTracker)).BeginInit();
            ((System.ComponentModel.ISupportInitialize)(this.trackBarGain)).BeginInit();
            ((System.ComponentModel.ISupportInitialize)(this.trackBarExposure)).BeginInit();
            this.SuspendLayout();
            // 
            // buttonTest
            // 
            this.buttonTest.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right)));
            this.buttonTest.Location = new System.Drawing.Point(304, 12);
            this.buttonTest.Name = "buttonTest";
            this.buttonTest.Size = new System.Drawing.Size(75, 23);
            this.buttonTest.TabIndex = 2;
            this.buttonTest.Text = "Test";
            this.buttonTest.UseVisualStyleBackColor = true;
            this.buttonTest.Click += new System.EventHandler(this.buttonTest_Click);
            // 
            // buttonStart
            // 
            this.buttonStart.Location = new System.Drawing.Point(112, 12);
            this.buttonStart.Name = "buttonStart";
            this.buttonStart.Size = new System.Drawing.Size(75, 23);
            this.buttonStart.TabIndex = 0;
            this.buttonStart.Text = "Start";
            this.buttonStart.UseVisualStyleBackColor = true;
            this.buttonStart.Click += new System.EventHandler(this.buttonStart_Click);
            // 
            // buttonStop
            // 
            this.buttonStop.Enabled = false;
            this.buttonStop.Location = new System.Drawing.Point(193, 12);
            this.buttonStop.Name = "buttonStop";
            this.buttonStop.Size = new System.Drawing.Size(75, 23);
            this.buttonStop.TabIndex = 1;
            this.buttonStop.Text = "Stop";
            this.buttonStop.UseVisualStyleBackColor = true;
            this.buttonStop.Click += new System.EventHandler(this.buttonStop_Click);
            // 
            // timer1
            // 
            this.timer1.Tick += new System.EventHandler(this.timer1_Tick);
            // 
            // buttonAscomTest
            // 
            this.buttonAscomTest.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right)));
            this.buttonAscomTest.Location = new System.Drawing.Point(292, 203);
            this.buttonAscomTest.Name = "buttonAscomTest";
            this.buttonAscomTest.Size = new System.Drawing.Size(82, 25);
            this.buttonAscomTest.TabIndex = 3;
            this.buttonAscomTest.Text = "ASCOM Test";
            this.buttonAscomTest.UseVisualStyleBackColor = true;
            this.buttonAscomTest.Click += new System.EventHandler(this.buttonAscomTest_Click);
            // 
            // buttonSynScan
            // 
            this.buttonSynScan.Location = new System.Drawing.Point(14, 205);
            this.buttonSynScan.Name = "buttonSynScan";
            this.buttonSynScan.Size = new System.Drawing.Size(118, 23);
            this.buttonSynScan.TabIndex = 4;
            this.buttonSynScan.Text = "SynScan";
            this.buttonSynScan.UseVisualStyleBackColor = false;
            this.buttonSynScan.Click += new System.EventHandler(this.buttonSynScan_Click);
            // 
            // textBoxSynScanInfo
            // 
            this.textBoxSynScanInfo.Anchor = ((System.Windows.Forms.AnchorStyles)((((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Bottom) 
            | System.Windows.Forms.AnchorStyles.Left) 
            | System.Windows.Forms.AnchorStyles.Right)));
            this.textBoxSynScanInfo.Location = new System.Drawing.Point(12, 473);
            this.textBoxSynScanInfo.Multiline = true;
            this.textBoxSynScanInfo.Name = "textBoxSynScanInfo";
            this.textBoxSynScanInfo.ScrollBars = System.Windows.Forms.ScrollBars.Both;
            this.textBoxSynScanInfo.Size = new System.Drawing.Size(367, 119);
            this.textBoxSynScanInfo.TabIndex = 5;
            // 
            // label1
            // 
            this.label1.AutoSize = true;
            this.label1.Location = new System.Drawing.Point(12, 17);
            this.label1.Name = "label1";
            this.label1.Size = new System.Drawing.Size(94, 12);
            this.label1.TabIndex = 6;
            this.label1.Text = "SVBONY Camera";
            // 
            // timer2
            // 
            this.timer2.Tick += new System.EventHandler(this.timer2_Tick);
            // 
            // pictureBoxSynScan
            // 
            this.pictureBoxSynScan.Location = new System.Drawing.Point(7, 196);
            this.pictureBoxSynScan.Name = "pictureBoxSynScan";
            this.pictureBoxSynScan.Size = new System.Drawing.Size(133, 41);
            this.pictureBoxSynScan.TabIndex = 8;
            this.pictureBoxSynScan.TabStop = false;
            // 
            // buttonSlewing
            // 
            this.buttonSlewing.Location = new System.Drawing.Point(146, 205);
            this.buttonSlewing.Name = "buttonSlewing";
            this.buttonSlewing.Size = new System.Drawing.Size(66, 23);
            this.buttonSlewing.TabIndex = 9;
            this.buttonSlewing.Text = "Slewing";
            this.buttonSlewing.UseVisualStyleBackColor = true;
            // 
            // label2
            // 
            this.label2.AutoSize = true;
            this.label2.Location = new System.Drawing.Point(194, 240);
            this.label2.Name = "label2";
            this.label2.Size = new System.Drawing.Size(28, 12);
            this.label2.TabIndex = 10;
            this.label2.Text = "UTC";
            // 
            // textBoxUTC
            // 
            this.textBoxUTC.Location = new System.Drawing.Point(228, 237);
            this.textBoxUTC.Name = "textBoxUTC";
            this.textBoxUTC.Size = new System.Drawing.Size(119, 19);
            this.textBoxUTC.TabIndex = 11;
            // 
            // textBoxAzimuth
            // 
            this.textBoxAzimuth.Location = new System.Drawing.Point(64, 261);
            this.textBoxAzimuth.Name = "textBoxAzimuth";
            this.textBoxAzimuth.Size = new System.Drawing.Size(118, 19);
            this.textBoxAzimuth.TabIndex = 13;
            // 
            // label3
            // 
            this.label3.AutoSize = true;
            this.label3.Location = new System.Drawing.Point(17, 264);
            this.label3.Name = "label3";
            this.label3.Size = new System.Drawing.Size(41, 12);
            this.label3.TabIndex = 12;
            this.label3.Text = "方位角";
            // 
            // textBoxAltitude
            // 
            this.textBoxAltitude.Location = new System.Drawing.Point(229, 261);
            this.textBoxAltitude.Name = "textBoxAltitude";
            this.textBoxAltitude.Size = new System.Drawing.Size(118, 19);
            this.textBoxAltitude.TabIndex = 15;
            // 
            // label4
            // 
            this.label4.AutoSize = true;
            this.label4.Location = new System.Drawing.Point(194, 264);
            this.label4.Name = "label4";
            this.label4.Size = new System.Drawing.Size(29, 12);
            this.label4.TabIndex = 14;
            this.label4.Text = "高度";
            // 
            // textBoxDeclination
            // 
            this.textBoxDeclination.Location = new System.Drawing.Point(229, 286);
            this.textBoxDeclination.Name = "textBoxDeclination";
            this.textBoxDeclination.Size = new System.Drawing.Size(118, 19);
            this.textBoxDeclination.TabIndex = 19;
            // 
            // label5
            // 
            this.label5.AutoSize = true;
            this.label5.Location = new System.Drawing.Point(194, 289);
            this.label5.Name = "label5";
            this.label5.Size = new System.Drawing.Size(29, 12);
            this.label5.TabIndex = 18;
            this.label5.Text = "赤緯";
            // 
            // textBoxRightAscension
            // 
            this.textBoxRightAscension.Location = new System.Drawing.Point(64, 286);
            this.textBoxRightAscension.Name = "textBoxRightAscension";
            this.textBoxRightAscension.Size = new System.Drawing.Size(118, 19);
            this.textBoxRightAscension.TabIndex = 17;
            // 
            // label6
            // 
            this.label6.AutoSize = true;
            this.label6.Location = new System.Drawing.Point(17, 289);
            this.label6.Name = "label6";
            this.label6.Size = new System.Drawing.Size(29, 12);
            this.label6.TabIndex = 16;
            this.label6.Text = "赤経";
            // 
            // buttonTracking
            // 
            this.buttonTracking.Location = new System.Drawing.Point(218, 205);
            this.buttonTracking.Name = "buttonTracking";
            this.buttonTracking.Size = new System.Drawing.Size(66, 23);
            this.buttonTracking.TabIndex = 20;
            this.buttonTracking.Text = "Tracking";
            this.buttonTracking.UseVisualStyleBackColor = true;
            // 
            // buttonUp
            // 
            this.buttonUp.Location = new System.Drawing.Point(30, 319);
            this.buttonUp.Name = "buttonUp";
            this.buttonUp.Size = new System.Drawing.Size(75, 23);
            this.buttonUp.TabIndex = 21;
            this.buttonUp.Tag = "U";
            this.buttonUp.Text = "Up";
            this.buttonUp.UseVisualStyleBackColor = true;
            this.buttonUp.MouseDown += new System.Windows.Forms.MouseEventHandler(this.button_MouseDown);
            this.buttonUp.MouseUp += new System.Windows.Forms.MouseEventHandler(this.button_MouseUp);
            // 
            // buttonDown
            // 
            this.buttonDown.Location = new System.Drawing.Point(111, 319);
            this.buttonDown.Name = "buttonDown";
            this.buttonDown.Size = new System.Drawing.Size(75, 23);
            this.buttonDown.TabIndex = 22;
            this.buttonDown.Tag = "D";
            this.buttonDown.Text = "Down";
            this.buttonDown.UseVisualStyleBackColor = true;
            this.buttonDown.MouseDown += new System.Windows.Forms.MouseEventHandler(this.button_MouseDown);
            this.buttonDown.MouseUp += new System.Windows.Forms.MouseEventHandler(this.button_MouseUp);
            // 
            // buttonLeft
            // 
            this.buttonLeft.Location = new System.Drawing.Point(192, 319);
            this.buttonLeft.Name = "buttonLeft";
            this.buttonLeft.Size = new System.Drawing.Size(75, 23);
            this.buttonLeft.TabIndex = 23;
            this.buttonLeft.Tag = "L";
            this.buttonLeft.Text = "Left";
            this.buttonLeft.UseVisualStyleBackColor = true;
            this.buttonLeft.MouseDown += new System.Windows.Forms.MouseEventHandler(this.button_MouseDown);
            this.buttonLeft.MouseUp += new System.Windows.Forms.MouseEventHandler(this.button_MouseUp);
            // 
            // buttonRight
            // 
            this.buttonRight.Location = new System.Drawing.Point(272, 319);
            this.buttonRight.Name = "buttonRight";
            this.buttonRight.Size = new System.Drawing.Size(75, 23);
            this.buttonRight.TabIndex = 24;
            this.buttonRight.Tag = "R";
            this.buttonRight.Text = "Right";
            this.buttonRight.UseVisualStyleBackColor = true;
            this.buttonRight.MouseDown += new System.Windows.Forms.MouseEventHandler(this.button_MouseDown);
            this.buttonRight.MouseUp += new System.Windows.Forms.MouseEventHandler(this.button_MouseUp);
            // 
            // buttonSatelliteTrackerTest
            // 
            this.buttonSatelliteTrackerTest.Location = new System.Drawing.Point(14, 367);
            this.buttonSatelliteTrackerTest.Name = "buttonSatelliteTrackerTest";
            this.buttonSatelliteTrackerTest.Size = new System.Drawing.Size(118, 23);
            this.buttonSatelliteTrackerTest.TabIndex = 25;
            this.buttonSatelliteTrackerTest.Text = "SatelliteTracker";
            this.buttonSatelliteTrackerTest.UseVisualStyleBackColor = true;
            this.buttonSatelliteTrackerTest.Click += new System.EventHandler(this.buttonSatelliteTrackerTest_Click);
            // 
            // labelSatelliteTracker
            // 
            this.labelSatelliteTracker.AutoSize = true;
            this.labelSatelliteTracker.Location = new System.Drawing.Point(146, 372);
            this.labelSatelliteTracker.Name = "labelSatelliteTracker";
            this.labelSatelliteTracker.Size = new System.Drawing.Size(86, 12);
            this.labelSatelliteTracker.TabIndex = 26;
            this.labelSatelliteTracker.Text = "satellite tracker";
            // 
            // buttonSatelliteRight
            // 
            this.buttonSatelliteRight.Location = new System.Drawing.Point(272, 408);
            this.buttonSatelliteRight.Name = "buttonSatelliteRight";
            this.buttonSatelliteRight.Size = new System.Drawing.Size(75, 23);
            this.buttonSatelliteRight.TabIndex = 30;
            this.buttonSatelliteRight.Tag = "R";
            this.buttonSatelliteRight.Text = "Right";
            this.buttonSatelliteRight.UseVisualStyleBackColor = true;
            this.buttonSatelliteRight.MouseDown += new System.Windows.Forms.MouseEventHandler(this.buttonSatellite_MouseDown);
            this.buttonSatelliteRight.MouseUp += new System.Windows.Forms.MouseEventHandler(this.buttonSatellite_MouseUp);
            // 
            // buttonSatelliteLeft
            // 
            this.buttonSatelliteLeft.Location = new System.Drawing.Point(192, 408);
            this.buttonSatelliteLeft.Name = "buttonSatelliteLeft";
            this.buttonSatelliteLeft.Size = new System.Drawing.Size(75, 23);
            this.buttonSatelliteLeft.TabIndex = 29;
            this.buttonSatelliteLeft.Tag = "L";
            this.buttonSatelliteLeft.Text = "Left";
            this.buttonSatelliteLeft.UseVisualStyleBackColor = true;
            this.buttonSatelliteLeft.MouseDown += new System.Windows.Forms.MouseEventHandler(this.buttonSatellite_MouseDown);
            this.buttonSatelliteLeft.MouseUp += new System.Windows.Forms.MouseEventHandler(this.buttonSatellite_MouseUp);
            // 
            // buttonSatelliteDown
            // 
            this.buttonSatelliteDown.Location = new System.Drawing.Point(111, 408);
            this.buttonSatelliteDown.Name = "buttonSatelliteDown";
            this.buttonSatelliteDown.Size = new System.Drawing.Size(75, 23);
            this.buttonSatelliteDown.TabIndex = 28;
            this.buttonSatelliteDown.Tag = "D";
            this.buttonSatelliteDown.Text = "Down";
            this.buttonSatelliteDown.UseVisualStyleBackColor = true;
            this.buttonSatelliteDown.MouseDown += new System.Windows.Forms.MouseEventHandler(this.buttonSatellite_MouseDown);
            this.buttonSatelliteDown.MouseUp += new System.Windows.Forms.MouseEventHandler(this.buttonSatellite_MouseUp);
            // 
            // buttonSatelliteUp
            // 
            this.buttonSatelliteUp.Location = new System.Drawing.Point(30, 408);
            this.buttonSatelliteUp.Name = "buttonSatelliteUp";
            this.buttonSatelliteUp.Size = new System.Drawing.Size(75, 23);
            this.buttonSatelliteUp.TabIndex = 27;
            this.buttonSatelliteUp.Tag = "U";
            this.buttonSatelliteUp.Text = "Up";
            this.buttonSatelliteUp.UseVisualStyleBackColor = true;
            this.buttonSatelliteUp.MouseDown += new System.Windows.Forms.MouseEventHandler(this.buttonSatellite_MouseDown);
            this.buttonSatelliteUp.MouseUp += new System.Windows.Forms.MouseEventHandler(this.buttonSatellite_MouseUp);
            // 
            // buttonatelliteSpeedDown
            // 
            this.buttonatelliteSpeedDown.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right)));
            this.buttonatelliteSpeedDown.Location = new System.Drawing.Point(299, 437);
            this.buttonatelliteSpeedDown.Name = "buttonatelliteSpeedDown";
            this.buttonatelliteSpeedDown.Size = new System.Drawing.Size(75, 23);
            this.buttonatelliteSpeedDown.TabIndex = 32;
            this.buttonatelliteSpeedDown.Tag = "SD";
            this.buttonatelliteSpeedDown.Text = "SpdDown";
            this.buttonatelliteSpeedDown.UseVisualStyleBackColor = true;
            this.buttonatelliteSpeedDown.MouseDown += new System.Windows.Forms.MouseEventHandler(this.buttonSatellite_MouseDown);
            this.buttonatelliteSpeedDown.MouseUp += new System.Windows.Forms.MouseEventHandler(this.buttonSatellite_MouseUp);
            // 
            // buttonatelliteSpeedUp
            // 
            this.buttonatelliteSpeedUp.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right)));
            this.buttonatelliteSpeedUp.Location = new System.Drawing.Point(218, 437);
            this.buttonatelliteSpeedUp.Name = "buttonatelliteSpeedUp";
            this.buttonatelliteSpeedUp.Size = new System.Drawing.Size(75, 23);
            this.buttonatelliteSpeedUp.TabIndex = 31;
            this.buttonatelliteSpeedUp.Tag = "SU";
            this.buttonatelliteSpeedUp.Text = "SpdUp";
            this.buttonatelliteSpeedUp.UseVisualStyleBackColor = true;
            this.buttonatelliteSpeedUp.MouseDown += new System.Windows.Forms.MouseEventHandler(this.buttonSatellite_MouseDown);
            this.buttonatelliteSpeedUp.MouseUp += new System.Windows.Forms.MouseEventHandler(this.buttonSatellite_MouseUp);
            // 
            // pictureBoxSatelliteTracker
            // 
            this.pictureBoxSatelliteTracker.Location = new System.Drawing.Point(7, 358);
            this.pictureBoxSatelliteTracker.Name = "pictureBoxSatelliteTracker";
            this.pictureBoxSatelliteTracker.Size = new System.Drawing.Size(133, 41);
            this.pictureBoxSatelliteTracker.TabIndex = 33;
            this.pictureBoxSatelliteTracker.TabStop = false;
            // 
            // buttonChangeSize
            // 
            this.buttonChangeSize.Enabled = false;
            this.buttonChangeSize.Location = new System.Drawing.Point(225, 40);
            this.buttonChangeSize.Name = "buttonChangeSize";
            this.buttonChangeSize.Size = new System.Drawing.Size(75, 23);
            this.buttonChangeSize.TabIndex = 34;
            this.buttonChangeSize.Text = "Change";
            this.buttonChangeSize.UseVisualStyleBackColor = true;
            this.buttonChangeSize.Click += new System.EventHandler(this.buttonChangeSize_Click);
            // 
            // comboBoxChangeSize
            // 
            this.comboBoxChangeSize.FormattingEnabled = true;
            this.comboBoxChangeSize.Location = new System.Drawing.Point(87, 43);
            this.comboBoxChangeSize.Name = "comboBoxChangeSize";
            this.comboBoxChangeSize.Size = new System.Drawing.Size(132, 20);
            this.comboBoxChangeSize.TabIndex = 35;
            this.comboBoxChangeSize.SelectedIndexChanged += new System.EventHandler(this.comboBoxChangeSize_SelectedIndexChanged);
            // 
            // trackBarGain
            // 
            this.trackBarGain.LargeChange = 20;
            this.trackBarGain.Location = new System.Drawing.Point(87, 72);
            this.trackBarGain.Maximum = 500;
            this.trackBarGain.Name = "trackBarGain";
            this.trackBarGain.Size = new System.Drawing.Size(132, 45);
            this.trackBarGain.TabIndex = 36;
            this.trackBarGain.TickFrequency = 50;
            this.trackBarGain.Scroll += new System.EventHandler(this.trackBarGain_Scroll);
            // 
            // label7
            // 
            this.label7.AutoSize = true;
            this.label7.Location = new System.Drawing.Point(22, 45);
            this.label7.Name = "label7";
            this.label7.Size = new System.Drawing.Size(59, 12);
            this.label7.TabIndex = 38;
            this.label7.Text = "Resolution";
            // 
            // label8
            // 
            this.label8.AutoSize = true;
            this.label8.Location = new System.Drawing.Point(53, 75);
            this.label8.Name = "label8";
            this.label8.Size = new System.Drawing.Size(28, 12);
            this.label8.TabIndex = 39;
            this.label8.Text = "Gain";
            // 
            // label9
            // 
            this.label9.AutoSize = true;
            this.label9.Location = new System.Drawing.Point(29, 105);
            this.label9.Name = "label9";
            this.label9.Size = new System.Drawing.Size(52, 12);
            this.label9.TabIndex = 42;
            this.label9.Text = "Exposure";
            // 
            // trackBarExposure
            // 
            this.trackBarExposure.LargeChange = 200;
            this.trackBarExposure.Location = new System.Drawing.Point(87, 102);
            this.trackBarExposure.Maximum = 4000;
            this.trackBarExposure.Minimum = 1;
            this.trackBarExposure.Name = "trackBarExposure";
            this.trackBarExposure.Size = new System.Drawing.Size(132, 45);
            this.trackBarExposure.SmallChange = 10;
            this.trackBarExposure.TabIndex = 40;
            this.trackBarExposure.TickFrequency = 500;
            this.trackBarExposure.Value = 1;
            this.trackBarExposure.Scroll += new System.EventHandler(this.trackBarExposure_Scroll);
            // 
            // label10
            // 
            this.label10.AutoSize = true;
            this.label10.Location = new System.Drawing.Point(292, 105);
            this.label10.Name = "label10";
            this.label10.Size = new System.Drawing.Size(20, 12);
            this.label10.TabIndex = 43;
            this.label10.Text = "ms";
            // 
            // label11
            // 
            this.label11.AutoSize = true;
            this.label11.Location = new System.Drawing.Point(32, 144);
            this.label11.Name = "label11";
            this.label11.Size = new System.Drawing.Size(49, 12);
            this.label11.TabIndex = 44;
            this.label11.Text = "Detector";
            // 
            // comboBoxDetector
            // 
            this.comboBoxDetector.DataBindings.Add(new System.Windows.Forms.Binding("Text", global::SynScanControl.Properties.Settings.Default, "Detector", true, System.Windows.Forms.DataSourceUpdateMode.OnPropertyChanged));
            this.comboBoxDetector.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
            this.comboBoxDetector.FormattingEnabled = true;
            this.comboBoxDetector.Items.AddRange(new object[] {
            "none",
            "HOG",
            "SimpleBlob",
            "FAST",
            "EiganValueFeature",
            "HarrisFeature",
            "SIFT",
            "PyrLK(OpticalFlow)",
            "MaxObject"});
            this.comboBoxDetector.Location = new System.Drawing.Point(87, 141);
            this.comboBoxDetector.Name = "comboBoxDetector";
            this.comboBoxDetector.Size = new System.Drawing.Size(132, 20);
            this.comboBoxDetector.TabIndex = 45;
            this.comboBoxDetector.Text = global::SynScanControl.Properties.Settings.Default.Detector;
            this.comboBoxDetector.SelectedIndexChanged += new System.EventHandler(this.comboBoxDetector_SelectedIndexChanged);
            // 
            // textBoxExposure
            // 
            this.textBoxExposure.DataBindings.Add(new System.Windows.Forms.Binding("Text", global::SynScanControl.Properties.Settings.Default, "Exposure", true, System.Windows.Forms.DataSourceUpdateMode.OnPropertyChanged));
            this.textBoxExposure.Location = new System.Drawing.Point(225, 102);
            this.textBoxExposure.Name = "textBoxExposure";
            this.textBoxExposure.Size = new System.Drawing.Size(61, 19);
            this.textBoxExposure.TabIndex = 41;
            this.textBoxExposure.Text = global::SynScanControl.Properties.Settings.Default.Exposure;
            this.textBoxExposure.KeyPress += new System.Windows.Forms.KeyPressEventHandler(this.textBoxExposure_KeyPress);
            // 
            // textBoxGain
            // 
            this.textBoxGain.DataBindings.Add(new System.Windows.Forms.Binding("Text", global::SynScanControl.Properties.Settings.Default, "gain", true, System.Windows.Forms.DataSourceUpdateMode.OnPropertyChanged));
            this.textBoxGain.Location = new System.Drawing.Point(225, 72);
            this.textBoxGain.Name = "textBoxGain";
            this.textBoxGain.Size = new System.Drawing.Size(61, 19);
            this.textBoxGain.TabIndex = 37;
            this.textBoxGain.Text = global::SynScanControl.Properties.Settings.Default.Gain;
            this.textBoxGain.KeyPress += new System.Windows.Forms.KeyPressEventHandler(this.textBoxGain_KeyPress);
            // 
            // labelDriverInfo
            // 
            this.labelDriverInfo.AutoSize = true;
            this.labelDriverInfo.Location = new System.Drawing.Point(17, 240);
            this.labelDriverInfo.Name = "labelDriverInfo";
            this.labelDriverInfo.Size = new System.Drawing.Size(34, 12);
            this.labelDriverInfo.TabIndex = 46;
            this.labelDriverInfo.Text = "driver";
            // 
            // buttonWB
            // 
            this.buttonWB.Location = new System.Drawing.Point(272, 138);
            this.buttonWB.Name = "buttonWB";
            this.buttonWB.Size = new System.Drawing.Size(93, 23);
            this.buttonWB.TabIndex = 47;
            this.buttonWB.Text = "WhiteBalance";
            this.buttonWB.UseVisualStyleBackColor = true;
            this.buttonWB.Click += new System.EventHandler(this.buttonWB_Click);
            // 
            // FormMain
            // 
            this.AutoScaleDimensions = new System.Drawing.SizeF(6F, 12F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.ClientSize = new System.Drawing.Size(391, 604);
            this.Controls.Add(this.buttonWB);
            this.Controls.Add(this.labelDriverInfo);
            this.Controls.Add(this.comboBoxDetector);
            this.Controls.Add(this.label11);
            this.Controls.Add(this.label10);
            this.Controls.Add(this.label9);
            this.Controls.Add(this.textBoxExposure);
            this.Controls.Add(this.label8);
            this.Controls.Add(this.label7);
            this.Controls.Add(this.textBoxGain);
            this.Controls.Add(this.comboBoxChangeSize);
            this.Controls.Add(this.buttonChangeSize);
            this.Controls.Add(this.buttonatelliteSpeedDown);
            this.Controls.Add(this.buttonatelliteSpeedUp);
            this.Controls.Add(this.buttonSatelliteRight);
            this.Controls.Add(this.buttonSatelliteLeft);
            this.Controls.Add(this.buttonSatelliteDown);
            this.Controls.Add(this.buttonSatelliteUp);
            this.Controls.Add(this.labelSatelliteTracker);
            this.Controls.Add(this.buttonSatelliteTrackerTest);
            this.Controls.Add(this.buttonRight);
            this.Controls.Add(this.buttonLeft);
            this.Controls.Add(this.buttonDown);
            this.Controls.Add(this.buttonUp);
            this.Controls.Add(this.buttonTracking);
            this.Controls.Add(this.textBoxDeclination);
            this.Controls.Add(this.label5);
            this.Controls.Add(this.textBoxRightAscension);
            this.Controls.Add(this.label6);
            this.Controls.Add(this.textBoxAltitude);
            this.Controls.Add(this.label4);
            this.Controls.Add(this.textBoxAzimuth);
            this.Controls.Add(this.label3);
            this.Controls.Add(this.textBoxUTC);
            this.Controls.Add(this.label2);
            this.Controls.Add(this.buttonSlewing);
            this.Controls.Add(this.label1);
            this.Controls.Add(this.textBoxSynScanInfo);
            this.Controls.Add(this.buttonSynScan);
            this.Controls.Add(this.buttonAscomTest);
            this.Controls.Add(this.buttonStop);
            this.Controls.Add(this.buttonStart);
            this.Controls.Add(this.buttonTest);
            this.Controls.Add(this.pictureBoxSynScan);
            this.Controls.Add(this.pictureBoxSatelliteTracker);
            this.Controls.Add(this.trackBarExposure);
            this.Controls.Add(this.trackBarGain);
            this.MaximizeBox = false;
            this.MinimizeBox = false;
            this.Name = "FormMain";
            this.Text = "SynScanControl";
            ((System.ComponentModel.ISupportInitialize)(this.pictureBoxSynScan)).EndInit();
            ((System.ComponentModel.ISupportInitialize)(this.pictureBoxSatelliteTracker)).EndInit();
            ((System.ComponentModel.ISupportInitialize)(this.trackBarGain)).EndInit();
            ((System.ComponentModel.ISupportInitialize)(this.trackBarExposure)).EndInit();
            this.ResumeLayout(false);
            this.PerformLayout();

        }

        #endregion

        private System.Windows.Forms.Button buttonTest;
        private System.Windows.Forms.Button buttonStart;
        private System.Windows.Forms.Button buttonStop;
        private System.Windows.Forms.Timer timer1;
        private System.Windows.Forms.Button buttonAscomTest;
        private System.Windows.Forms.Button buttonSynScan;
        private System.Windows.Forms.TextBox textBoxSynScanInfo;
        private System.Windows.Forms.Label label1;
        private System.Windows.Forms.Timer timer2;
        private System.Windows.Forms.PictureBox pictureBoxSynScan;
        private System.Windows.Forms.Button buttonSlewing;
        private System.Windows.Forms.Label label2;
        private System.Windows.Forms.TextBox textBoxUTC;
        private System.Windows.Forms.TextBox textBoxAzimuth;
        private System.Windows.Forms.Label label3;
        private System.Windows.Forms.TextBox textBoxAltitude;
        private System.Windows.Forms.Label label4;
        private System.Windows.Forms.TextBox textBoxDeclination;
        private System.Windows.Forms.Label label5;
        private System.Windows.Forms.TextBox textBoxRightAscension;
        private System.Windows.Forms.Label label6;
        private System.Windows.Forms.Button buttonTracking;
        private System.Windows.Forms.Button buttonUp;
        private System.Windows.Forms.Button buttonDown;
        private System.Windows.Forms.Button buttonLeft;
        private System.Windows.Forms.Button buttonRight;
        private System.Windows.Forms.Button buttonSatelliteTrackerTest;
        private System.Windows.Forms.Label labelSatelliteTracker;
        private System.Windows.Forms.Button buttonSatelliteRight;
        private System.Windows.Forms.Button buttonSatelliteLeft;
        private System.Windows.Forms.Button buttonSatelliteDown;
        private System.Windows.Forms.Button buttonSatelliteUp;
        private System.Windows.Forms.Button buttonatelliteSpeedDown;
        private System.Windows.Forms.Button buttonatelliteSpeedUp;
        private System.Windows.Forms.PictureBox pictureBoxSatelliteTracker;
        private System.Windows.Forms.Button buttonChangeSize;
        private System.Windows.Forms.ComboBox comboBoxChangeSize;
        private System.Windows.Forms.TrackBar trackBarGain;
        private System.Windows.Forms.TextBox textBoxGain;
        private System.Windows.Forms.Label label7;
        private System.Windows.Forms.Label label8;
        private System.Windows.Forms.Label label9;
        private System.Windows.Forms.TextBox textBoxExposure;
        private System.Windows.Forms.TrackBar trackBarExposure;
        private System.Windows.Forms.Label label10;
        private System.Windows.Forms.Label label11;
        private System.Windows.Forms.ComboBox comboBoxDetector;
        private System.Windows.Forms.Label labelDriverInfo;
        private System.Windows.Forms.Button buttonWB;
    }
}

