using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Windows.Forms;
using RokDrummer.StageKit;
using RokDrummer.x360;
using Un4seen.Bass;
using Un4seen.Bass.AddOn.Mix;
using NautilusFREE;

namespace RokDrummer
{
    public partial class frmMain : Form
    {
        private readonly nTools nautilus;
        private readonly NemoTools Tools;
        private DTAParser Parser;
        private MIDIStuff MIDITools;
        private readonly List<MIDITrack> availableDrumCharts = new List<MIDITrack>();
        private StageKitController stageKit;
        private LedDisplay ledDisplay;
        private readonly DrumKit Drumkit;
        private static readonly Color mMenuHighlight = Color.FromArgb(135, 0, 0);
        private static readonly Color mMenuBackground = Color.Black;
        private static readonly Color mMenuText = Color.Gray;
        private static readonly Color mMenuBorder = Color.WhiteSmoke;
        private readonly Color ChartOrange = Color.FromArgb(byte.MaxValue, 126, 0);
        private readonly Color ChartBlue = Color.FromArgb(0, 0, byte.MaxValue);
        private readonly Color ChartYellow = Color.FromArgb(242, 226, 0);
        private readonly Color ChartRed = Color.FromArgb(byte.MaxValue, 0, 0);
        private readonly Color ChartGreen = Color.FromArgb(0, byte.MaxValue, 0);
        private List<string> DrumKits;
        private string ActiveDrumKit;
        public double DrumVolume = 1.00;
        public double TrackVolume = 0.75;
        private readonly string ConfigFile;
        private readonly string LegacyLayoutFile;
        private readonly string LayoutSettingsPath;
        private Dictionary<string, Point> initialLayoutPositions;
        private bool layoutDirty;
        private const int NORMAL_WIDTH = 934;
        private const int EXTENDED_WIDTH = 1500;
        private bool showUpdateMessage;
        private const string AppName = "Rok Drummer";
        private const string NothingLoaded = "No song loaded...click button to load or drag/drop here...";
        private string SongArtist;
        private string SongTitle;
        private string SongLength;
        private double SongLengthDouble;
        private double PlaybackSeconds;
        private int BassMixer;
        private int BassStream;
        private bool audioPointerAllocated;
        private FolderSong folderSong;
        private FolderAudioSession folderAudioSession;
        private const int BassBuffer = 100;
        private int MetronomeTempo = 120;

        private Bitmap RESOURCE_BACKGROUND;
        private Bitmap RESOURCE_PANEL;
        private Bitmap RESOURCE_TRACK;
        private Bitmap RESOURCE_TRACK_SOLO;
        private Bitmap RESOURCE_METRONOME;
        private Bitmap RESOURCE_SNARE;
        private Bitmap RESOURCE_TOM_Y;
        private Bitmap RESOURCE_TOM_B;
        private Bitmap RESOURCE_TOM_G;
        private Bitmap RESOURCE_TOM_OD;
        private Bitmap RESOURCE_CYMBAL_Y;
        private Bitmap RESOURCE_CYMBAL_B;
        private Bitmap RESOURCE_CYMBAL_G;
        private Bitmap RESOURCE_CYMBAL_OD;
        private Keys KEY_SNARE = Keys.A;
        private Keys KEY_FLAM = Keys.W;
        private Keys KEY_TOM_Y = Keys.S;
        private Keys KEY_TOM_B = Keys.D;
        private Keys KEY_TOM_G = Keys.F;
        private Keys KEY_HIHAT = Keys.K;
        private Keys KEY_RIDE = Keys.L;
        private Keys KEY_CRASH = Keys.OemSemicolon;
        private Keys KEY_KICK_PEDAL = Keys.Space;
        private Keys KEY_HIHAT_PEDAL = Keys.J;
        private Keys KEY_VOLUME_UP = Keys.Add;
        private Keys KEY_VOLUME_DOWN = Keys.Subtract;
        private Keys KEY_PREV_KIT = Keys.PageUp;
        private Keys KEY_NEXT_KIT = Keys.PageDown;
        private int STREAM_METRONOME;
        private int STREAM_METRONOME_BEAT;
        private readonly DrumInputFrame controllerFrame = new DrumInputFrame();
        private readonly DrumInputTracker controllerTracker = new DrumInputTracker();
        private IDrumInputSource drumInputSource;
        private string lastControllerDiagnostic;
        private DrumControllerProfile configuredControllerProfile;
        private int configuredControllerPlayer = -1;
        private int activeStageKitIndex = -1;
        private readonly bool[] connectedXInputSlots = new bool[4];
        private readonly List<string> EmulatorFiles = new List<string>
        {
            "dinput8.dll",
            "xbox360cemu.ini",
            "xinput1_3.dll",
            "xinput9_1_0.dll"
        };

        private int MetronomeCount;
        private MIDITrack ActiveChart;
        private List<bool> STATE_INPUT;
        private List<PictureBox> DrumKitComponents;
        private List<Bitmap> DrumKitResources;
        private DrumSampleBank drumSamples;
        private bool audioInitialized;
        private bool initializationComplete;
        private bool closing;
        private bool resourcesDisposed;
        private string initializationError;
        private DateTime lastDrumError;
        private DateTime lastControllerError;
        private const int DRUM_PARTS = DrumInputFrame.PadCount;
        private readonly string LayoutPath;
        private string CurrentLayout;
        private int drumUserIndex = 0;
        private int stageKitIndex = 1;

        public frmMain()
        {
            InitializeComponent();
            menuStrip.Renderer = new DarkRenderer();
            Width = NORMAL_WIDTH;
            Tools = new NemoTools();
            Parser = new DTAParser();
            MIDITools = new MIDIStuff();
            nautilus = new nTools();
            Drumkit = new DrumKit();
            ledDisplay = new LedDisplay();
            LayoutPath = Application.StartupPath + "\\layouts\\";
            CurrentLayout = LayoutPath + "rb2\\";
            ConfigFile = Application.StartupPath + "\\bin\\drummer.config";
            LegacyLayoutFile = Path.Combine(Application.StartupPath, "bin", "layout.config");
            LayoutSettingsPath = Path.Combine(Application.StartupPath, "bin", "layouts");
            if (!Directory.Exists(Application.StartupPath + "\\bin\\"))
            {
                Directory.CreateDirectory(Application.StartupPath + "\\bin\\");
            }
            if (!Directory.Exists(Application.StartupPath + "\\kits\\"))
            {
                Directory.CreateDirectory(Application.StartupPath + "\\kits\\");
            }

            PrepareResources();
            initialLayoutPositions = LayoutControls().ToDictionary(pair => pair.Key, pair => pair.Value.Location);
            try
            {
                CheckBass(Bass.BASS_Init(-1, 44100, BASSInit.BASS_DEVICE_DEFAULT, Handle),
                    "Initializing audio");
                audioInitialized = true;
                Bass.BASS_SetConfig(BASSConfig.BASS_CONFIG_BUFFER, BassBuffer);
                Bass.BASS_SetConfig(BASSConfig.BASS_CONFIG_UPDATEPERIOD, 5);
            }
            catch (Exception ex)
            {
                initializationError = ex.Message;
                Trace.WriteLine(ex);
                return;
            }
            MouseWheel += frmMain_MouseWheel;
            if (!Directory.Exists(LayoutPath)) return;
            layoutCustom.Enabled = File.Exists(LayoutPath + "custom\\layout.config");
        }

        private void PrepareResources()
        {
            STATE_INPUT = new List<bool>();
            DrumKitComponents = new List<PictureBox>();
            DrumKitResources = new List<Bitmap>();
            drumSamples = new DrumSampleBank(DRUM_PARTS);
            for (var i = 0; i < DRUM_PARTS; i++)
            {
                STATE_INPUT.Add(false);
                DrumKitComponents.Add(null);
                DrumKitResources.Add(null);
            }
            DrumKitComponents[Drumkit.Snare] = picSnare;
            DrumKitComponents[Drumkit.Flam] = picSnare;
            DrumKitComponents[Drumkit.TomYellow] = picTomY;
            DrumKitComponents[Drumkit.TomBlue] = picTomB;
            DrumKitComponents[Drumkit.TomGreen] = picTomG;
            DrumKitComponents[Drumkit.HiHatOpen] = picHiHat;
            DrumKitComponents[Drumkit.HiHatClosed] = picHiHat;
            DrumKitComponents[Drumkit.Ride] = picRide;
            DrumKitComponents[Drumkit.Crash] = picCrash;
            DrumKitComponents[Drumkit.KickPedal] = picRPedal;
            DrumKitComponents[Drumkit.HiHatPedal] = picLPedal;
        }

        private void frmMain_MouseWheel(object sender, MouseEventArgs e)
        {
            if (SongLengthDouble <= 0 || e.Delta == 0) return;
            double time = Math.Max(0, Math.Min(Math.Max(0, SongLengthDouble - 0.01),
                PlaybackSeconds + (e.Delta > 0 ? 1.0 : -1.0)));
            var state = Bass.BASS_ChannelIsActive(BassMixer);
            PlaybackSeconds = time;
            if (folderSong != null)
            {
                // Rebuild from the same timestamp for every stem, including stems that
                // ended before this seek. Preserve the paused state without playing audio.
                if (state == BASSActive.BASS_ACTIVE_PLAYING)
                    StartPlayback();
                else if (state == BASSActive.BASS_ACTIVE_PAUSED)
                    StopBASS();
            }
            else if (state == BASSActive.BASS_ACTIVE_PLAYING || state == BASSActive.BASS_ACTIVE_PAUSED)
            {
                BassMix.BASS_Mixer_ChannelSetPosition(BassStream,
                    Bass.BASS_ChannelSeconds2Bytes(BassStream, PlaybackSeconds));
            }
            ResetPlayedNotes();
            UpdateTime();
            picTrack.Invalidate();
        }
        private void SaveConfig()
        {
            var values = new Dictionary<string, object>
            {
                ["DrumVolume"] = DrumVolume,
                ["TrackVolume"] = TrackVolume,
                ["ForceHiHatClosed"] = forceClosedHihat.Checked,
                ["DoubleBassPedal"] = doubleBassPedal.Checked,
                ["PlayAlongMode"] = playAlongMode.Checked,
                ["SilenceDrumTrack"] = silenceDrumsTrack.Checked,
                ["ShowMetronome"] = showMetronome.Checked,
                ["MetronomeTempo"] = MetronomeTempo,
                ["KeyMapSnare"] = KEY_SNARE,
                ["KeyMapFlam"] = KEY_FLAM,
                ["KeyMapYellowTom"] = KEY_TOM_Y,
                ["KeyMapBlueTom"] = KEY_TOM_B,
                ["KeyMapGreenTom"] = KEY_TOM_G,
                ["KeyMapHiHat"] = KEY_HIHAT,
                ["KeyMapRide"] = KEY_RIDE,
                ["KeyMapCrash"] = KEY_CRASH,
                ["KeyMapBassPedal"] = KEY_KICK_PEDAL,
                ["KeyMapHiHatPedal"] = KEY_HIHAT_PEDAL,
                ["KeyMapNextKit"] = KEY_NEXT_KIT,
                ["KeyMapPrevKit"] = KEY_PREV_KIT,
                ["KeyMapVolumeUp"] = KEY_VOLUME_UP,
                ["KeyMapVolumeDown"] = KEY_VOLUME_DOWN,
                ["LastActiveKit"] = cboKits.SelectedItem?.ToString() ?? "",
                ["RockBand1Kit"] = rockBand1.Checked,
                ["RockBand2Kit"] = rockBand2.Checked,
                ["RockBand4Kit"] = rockBand4.Checked,
                ["PS3EKit"] = pS3EKit.Checked,
                ["PS3GH5Kit"] = pS3GH5Kit.Checked,
                ["PS4RB4Kit"] = pS4RB4.Checked,
                ["PCStageTourKit"] = pcStageTour.Checked,
                // Store just the layout name so moving the application does not break it.
                ["LayoutPath"] = Path.GetFileName(CurrentLayout.TrimEnd('\\', '/')),
                ["ShowChartSelection"] = showChartSelection.Checked,
                ["AutoPlayChart"] = autoPlayWithChart.Checked,
                ["DoProDrums"] = radioProDrums.Checked,
                ["LayoutIon"] = layoutIon.Checked,
                ["LayoutRB1"] = layoutRB1.Checked,
                ["LayoutRB2"] = layoutRB2.Checked,
                ["LayoutTron"] = layoutTron.Checked,
                ["LayoutCustom"] = layoutCustom.Checked,
                ["LayoutGH5"] = layoutGH5.Checked,
                ["LayoutStageTour"] = layoutStageTour.Checked,
                ["UseVelocityData"] = hitVelocityControlsSampleVolume.Checked
            };
            WriteSettings(ConfigFile, values);
        }

        private bool WriteSettings(string path, IEnumerable<KeyValuePair<string, object>> values)
        {
            try
            {
                SettingsFile.Write(path, "//Created with " + AppName + " " + GetAppVersion(), values);
                return true;
            }
            catch (Exception ex)
            {
                Debug.WriteLine(ex);
                MessageBox.Show("Couldn't save " + Path.GetFileName(path) + ":\n" + ex.Message,
                    AppName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
        }

        private string CurrentLayoutName => Path.GetFileName(CurrentLayout.TrimEnd('\\', '/'));

        // Keep the installed layout as the reset baseline, and save user positions separately.
        private string CurrentLayoutSettingsFile => Path.Combine(LayoutSettingsPath, CurrentLayoutName + ".config");

        private IEnumerable<KeyValuePair<string, Control>> LayoutControls()
        {
            yield return new KeyValuePair<string, Control>("DrumKits", panelKits);
            yield return new KeyValuePair<string, Control>("Charts", panelCharts);
            yield return new KeyValuePair<string, Control>("Metronome", panelMetronome);
            foreach (var component in DrumKitComponents.Where(c => c != null).Distinct())
                yield return new KeyValuePair<string, Control>(component.Name, component);
        }

        private bool SaveLayout()
        {
            if (!layoutDirty) return true;
            var positions = LayoutControls().ToDictionary(pair => pair.Key,
                pair => (object)FormatLocation(pair.Value.Location));
            if (!WriteSettings(CurrentLayoutSettingsFile, positions)) return false;
            layoutDirty = false;
            return true;
        }

        private static string FormatLocation(Point point)
            => point.X.ToString(CultureInfo.InvariantCulture) + "," + point.Y.ToString(CultureInfo.InvariantCulture);

        private void LoadLayout()
        {
            var defaults = SettingsFile.Read(Path.Combine(CurrentLayout, "layout.config"));
            var custom = SettingsFile.Read(CurrentLayoutSettingsFile);
            foreach (var pair in LayoutControls())
            {
                var defaultLocation = defaults.Location(pair.Key, initialLayoutPositions[pair.Key]);
                pair.Value.Location = custom.Location(pair.Key, defaultLocation);
            }
            layoutDirty = false;
        }

        // Older versions only remembered the last layout's positions. Transfer that one
        // legacy file once, keeping a backup so Reset Layout cannot accidentally restore it.
        private void MigrateLegacyLayout(SettingsFile settings)
        {
            if (!File.Exists(LegacyLayoutFile)) return;
            string backup = LegacyLayoutFile + ".legacy.bak";
            if (File.Exists(backup)) return;
            try
            {
                var defaults = SettingsFile.Read(Path.Combine(CurrentLayout, "layout.config"));
                var legacy = SettingsFile.Read(LegacyLayoutFile);
                string lastLayout = Path.GetFileName(settings.Text("LayoutPath").TrimEnd('\\', '/'));
                // Only migrate when the saved layout is explicitly identified. An old shared
                // file with no matching layout name cannot safely be assigned to a new kit.
                bool matches = string.Equals(lastLayout, CurrentLayoutName, StringComparison.OrdinalIgnoreCase);
                bool changed = matches && LayoutControls().Any(pair =>
                {
                    Point baseline = defaults.Location(pair.Key, initialLayoutPositions[pair.Key]);
                    return legacy.Location(pair.Key, baseline) != baseline;
                });
                File.Move(LegacyLayoutFile, backup);
                if (changed && !File.Exists(CurrentLayoutSettingsFile))
                {
                    Directory.CreateDirectory(LayoutSettingsPath);
                    File.Copy(backup, CurrentLayoutSettingsFile);
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine(ex);
                MessageBox.Show("Could not migrate the previous layout positions. Your old file has been preserved.\n" + ex.Message,
                    AppName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void LoadConfig()
        {
            var settings = SettingsFile.Read(ConfigFile);
            DrumVolume = settings.Volume("DrumVolume", DrumVolume);
            TrackVolume = settings.Volume("TrackVolume", TrackVolume);
            forceClosedHihat.Checked = settings.Boolean("ForceHiHatClosed", forceClosedHihat.Checked);
            doubleBassPedal.Checked = settings.Boolean("DoubleBassPedal", doubleBassPedal.Checked);
            playAlongMode.Checked = settings.Boolean("PlayAlongMode", playAlongMode.Checked);
            silenceDrumsTrack.Checked = settings.Boolean("SilenceDrumTrack", silenceDrumsTrack.Checked);
            showMetronome.Checked = settings.Boolean("ShowMetronome", showMetronome.Checked);
            panelMetronome.Visible = showMetronome.Checked;
            MetronomeTempo = settings.Integer("MetronomeTempo", MetronomeTempo, 10, 500);
            KEY_SNARE = settings.EnumValue("KeyMapSnare", KEY_SNARE);
            KEY_FLAM = settings.EnumValue("KeyMapFlam", KEY_FLAM);
            KEY_TOM_Y = settings.EnumValue("KeyMapYellowTom", KEY_TOM_Y);
            KEY_TOM_B = settings.EnumValue("KeyMapBlueTom", KEY_TOM_B);
            KEY_TOM_G = settings.EnumValue("KeyMapGreenTom", KEY_TOM_G);
            KEY_HIHAT = settings.EnumValue("KeyMapHiHat", KEY_HIHAT);
            KEY_RIDE = settings.EnumValue("KeyMapRide", KEY_RIDE);
            KEY_CRASH = settings.EnumValue("KeyMapCrash", KEY_CRASH);
            KEY_KICK_PEDAL = settings.EnumValue("KeyMapBassPedal", KEY_KICK_PEDAL);
            KEY_HIHAT_PEDAL = settings.EnumValue("KeyMapHiHatPedal", KEY_HIHAT_PEDAL);
            KEY_NEXT_KIT = settings.EnumValue("KeyMapNextKit", KEY_NEXT_KIT);
            KEY_PREV_KIT = settings.EnumValue("KeyMapPrevKit", KEY_PREV_KIT);
            KEY_VOLUME_UP = settings.EnumValue("KeyMapVolumeUp", KEY_VOLUME_UP);
            KEY_VOLUME_DOWN = settings.EnumValue("KeyMapVolumeDown", KEY_VOLUME_DOWN);
            ActiveDrumKit = settings.Text("LastActiveKit");

            // Exactly one controller model is restored. Legacy configs did not save RB4/PS4.
            var selectedKit = settings.Boolean("PCStageTourKit", false) ? pcStageTour :
            settings.Boolean("RockBand1Kit", false) ? rockBand1 :
            settings.Boolean("RockBand4Kit", false) ? rockBand4 :
            settings.Boolean("PS3EKit", false) ? pS3EKit :
            settings.Boolean("PS3GH5Kit", false) ? pS3GH5Kit :
            settings.Boolean("PS4RB4Kit", false) ? pS4RB4 : rockBand2;

                    foreach (var item in new[] { rockBand1, rockBand2, rockBand4,
            pS3EKit, pS3GH5Kit, pS4RB4, pcStageTour })
                    {
                        item.Checked = item == selectedKit;
                    }

            showChartSelection.Checked = settings.Boolean("ShowChartSelection", showChartSelection.Checked);
            autoPlayWithChart.Checked = settings.Boolean("AutoPlayChart", autoPlayWithChart.Checked);
            radioProDrums.Checked = settings.Boolean("DoProDrums", radioProDrums.Checked);
            radioDrums.Checked = !radioProDrums.Checked;
            hitVelocityControlsSampleVolume.Checked = settings.Boolean("UseVelocityData", hitVelocityControlsSampleVolume.Checked);

            RestoreLayoutSelection(settings);
            MigrateLegacyLayout(settings);
            Width = playAlongMode.Checked ? EXTENDED_WIDTH : NORMAL_WIDTH;
            LoadLayout();
            UpdateTrackVolume();
            UpdateMetronome();
            SelectActiveKit();
        }

        private Dictionary<string, ToolStripMenuItem> LayoutMenuItems()
        {
            return new Dictionary<string, ToolStripMenuItem>(StringComparer.OrdinalIgnoreCase)
            {
                ["ion"] = layoutIon,
                ["rb1"] = layoutRB1,
                ["rb2"] = layoutRB2,
                ["tron"] = layoutTron,
                ["custom"] = layoutCustom,
                ["gh5"] = layoutGH5,
                ["stagetour"] = layoutStageTour
            };
        }

        private void UpdateLayoutMenuSelection()
        {
            foreach (var item in LayoutMenuItems())
                item.Value.Checked = item.Key.Equals(CurrentLayoutName, StringComparison.OrdinalIgnoreCase);
        }

        private void RestoreLayoutSelection(SettingsFile settings)
        {
            var layouts = LayoutMenuItems();
            string name = "";
            try { name = Path.GetFileName(settings.Text("LayoutPath").TrimEnd('\\', '/')); }
            catch (ArgumentException) { }
            // Also tolerate older settings that only contain the selected layout flag.
            if (!layouts.ContainsKey(name))
            {
                name = settings.Boolean("LayoutIon", false) ? "ion" :
                    settings.Boolean("LayoutRB1", false) ? "rb1" :
                    settings.Boolean("LayoutTron", false) ? "tron" :
                    settings.Boolean("LayoutCustom", false) ? "custom" :
                    settings.Boolean("LayoutGH5", false) ? "gh5" :
                    settings.Boolean("LayoutStageTour", false) ? "stagetour" : "rb2";
            }
            if (!File.Exists(Path.Combine(LayoutPath, name, "layout.config"))) name = "rb2";
            CurrentLayout = Path.Combine(LayoutPath, name) + Path.DirectorySeparatorChar;
            UpdateLayoutMenuSelection();
        }

        private void SelectActiveKit()
        {
            if (cboKits.Items.Count == 0) return;
            int index = cboKits.FindStringExact(ActiveDrumKit ?? "");
            cboKits.SelectedIndex = index >= 0 ? index : 0;
        }
        private void UpdateDrumKit()
        {
            if (rockBand1.Checked)
            {
                layoutRB1.PerformClick();
            }
            else if (pS3GH5Kit.Checked)
            {
                layoutGH5.PerformClick();
            }
            else if (pcStageTour.Checked)
            {
                layoutStageTour.PerformClick();
            }
            else
            {
                layoutRB2.PerformClick();
            }
            if (!pS3EKit.Checked && !pS3GH5Kit.Checked) return;
            foreach (
                var file in
                    EmulatorFiles.Where(
                        file =>
                            !File.Exists(Application.StartupPath + "\\" + file) &&
                            File.Exists(Application.StartupPath + "\\emu\\" + file)))
            {
                try
                {
                    File.Copy(Application.StartupPath + "\\emu\\" + file, Application.StartupPath + "\\" + file);
                }
                catch (Exception ex)
                {
                    MessageBox.Show("Error copying emulator files:\n" + ex.Message + "\n\nCan't enable that drum kit",
                        AppName, MessageBoxButtons.OK, MessageBoxIcon.Error);
                    pS3EKit.Checked = false;
                    pS3GH5Kit.Checked = false;
                    rockBand2.Checked = true;
                    UpdateDrumKit();
                    return;
                }
            }
        }

        private static string GetAppVersion()
        {
            var vers = Assembly.GetExecutingAssembly().GetName().Version;
            return "v" + String.Format("{0}.{1}.{2}", vers.Major, vers.Minor, vers.Build);
        }

        private bool LoadLayoutImages()
        {
            Bitmap background = null;
            var newImages = Enumerable.Repeat<Bitmap>(null, DRUM_PARTS).ToList();
            try
            {
                background = (Bitmap)Tools.NemoLoadImage(CurrentLayout + "background.jpg");
                newImages[Drumkit.Snare] = (Bitmap)Tools.NemoLoadImage(CurrentLayout + "hit_snare.png");
                newImages[Drumkit.Flam] = newImages[Drumkit.Snare];
                newImages[Drumkit.TomYellow] = (Bitmap)Tools.NemoLoadImage(CurrentLayout + "hit_tom_y.png");
                newImages[Drumkit.TomBlue] = (Bitmap)Tools.NemoLoadImage(CurrentLayout + "hit_tom_b.png");
                newImages[Drumkit.TomGreen] = (Bitmap)Tools.NemoLoadImage(CurrentLayout + "hit_tom_g.png");
                newImages[Drumkit.HiHatOpen] = (Bitmap)Tools.NemoLoadImage(CurrentLayout + "hit_cymbal_y.png");
                newImages[Drumkit.HiHatClosed] = newImages[Drumkit.HiHatOpen];
                newImages[Drumkit.Ride] = (Bitmap)Tools.NemoLoadImage(CurrentLayout + "hit_cymbal_b.png");
                newImages[Drumkit.Crash] = (Bitmap)Tools.NemoLoadImage(CurrentLayout + "hit_cymbal_g.png");
                newImages[Drumkit.KickPedal] = (Bitmap)Tools.NemoLoadImage(CurrentLayout + "hit_pedal_r.png");
                newImages[Drumkit.HiHatPedal] = (Bitmap)Tools.NemoLoadImage(CurrentLayout + "hit_pedal_l.png");
                if (background == null) throw new FileNotFoundException("Layout background.jpg is missing.");
            }
            catch (Exception ex)
            {
                background?.Dispose();
                foreach (var image in newImages.Where(image => image != null).Distinct()) image.Dispose();
                MessageBox.Show("Could not load layout images: " + ex.Message,
                    AppName, MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }
            var oldBackground = RESOURCE_BACKGROUND;
            var oldImages = DrumKitResources;
            foreach (var box in DrumKitComponents.Distinct()) box.Image = null;
            RESOURCE_BACKGROUND = background;
            DrumKitResources = newImages;
            BackgroundImage = RESOURCE_BACKGROUND;
            UpdateDrumKitComponents();
            for (int i = 0; i < DRUM_PARTS; i++)
                if (customizeLayout.Checked || STATE_INPUT[i]) DrumKitComponents[i].Image = DrumKitResources[i];
            oldBackground?.Dispose();
            foreach (var image in oldImages.Where(image => image != null).Distinct()) image.Dispose();
            return true;
        }

        private void LoadImages()
        {
            var res = Application.StartupPath + "\\res\\";
            if (!Directory.Exists(res))
            {
                MessageBox.Show("Missing \\res\\ folder, no images will be loaded", AppName, MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
                return;
            }
            try
            {
                LoadLayoutImages();
                RESOURCE_PANEL = (Bitmap)Tools.NemoLoadImage(res + "panel.jpg");
                RESOURCE_METRONOME = (Bitmap)Tools.NemoLoadImage(res + "metronome.png");
                RESOURCE_SNARE = (Bitmap)Tools.NemoLoadImage(res + "snare.png");
                RESOURCE_TOM_Y = (Bitmap)Tools.NemoLoadImage(res + "tom_y.png");
                RESOURCE_TOM_B = (Bitmap)Tools.NemoLoadImage(res + "tom_b.png");
                RESOURCE_TOM_G = (Bitmap)Tools.NemoLoadImage(res + "tom_g.png");
                RESOURCE_TOM_OD = (Bitmap)Tools.NemoLoadImage(res + "tom_od.png");
                RESOURCE_CYMBAL_Y = (Bitmap)Tools.NemoLoadImage(res + "cymbal_y.png");
                RESOURCE_CYMBAL_B = (Bitmap)Tools.NemoLoadImage(res + "cymbal_b.png");
                RESOURCE_CYMBAL_G = (Bitmap)Tools.NemoLoadImage(res + "cymbal_g.png");
                RESOURCE_CYMBAL_OD = (Bitmap)Tools.NemoLoadImage(res + "cymbal_od.png");
            }
            catch (Exception)
            {
                MessageBox.Show(
                    "Some of the resource images were missing so I couldn't load them\n" + AppName +
                    " includes all the necessary images when you download it, " +
                    "if you're going to modify it, you need to make sure your modified files have the exact same name as the original files",
                    AppName, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            panelControls.BackgroundImage = RESOURCE_PANEL;
            panelMetronome.BackgroundImage = RESOURCE_METRONOME;
            try
            {
                FreeStream(ref STREAM_METRONOME);
                FreeStream(ref STREAM_METRONOME_BEAT);
                STREAM_METRONOME = Bass.BASS_StreamCreateFile(res + "metronome.wav", 0L, 0L, BASSFlag.BASS_SAMPLE_FLOAT);
                STREAM_METRONOME_BEAT = Bass.BASS_StreamCreateFile(res + "metronome_beat.wav", 0L, 0L,
                    BASSFlag.BASS_SAMPLE_FLOAT);
                if (STREAM_METRONOME == 0 || STREAM_METRONOME_BEAT == 0)
                    throw new InvalidOperationException("One or more metronome samples could not be opened.");
            }
            catch (Exception ex)
            {
                MessageBox.Show("Error loading the metronome WAV file:\n" + ex.Message, AppName, MessageBoxButtons.OK,
                    MessageBoxIcon.Exclamation);
            }
        }

        private void UpdateDrumKitComponents()
        {
            for (var i = 0; i < DRUM_PARTS; i++)
            {
                DrumKitComponents[i].Visible = DrumKitResources[i] != null;
                if (DrumKitResources[i] == null) continue;
                DrumKitComponents[i].Size = DrumKitResources[i].Size;
            }
        }

        private void FixImageTransparency()
        {
            LoadImages();
            var hitBoxes = new List<PictureBox>
            {
                picSnare,
                picTomY,
                picTomB,
                picTomG,
                picHiHat,
                picRide,
                picCrash,
                picLPedal,
                picRPedal
            };
            foreach (var box in hitBoxes)
            {
                var pos = PointToScreen(box.Location);
                pos = PointToClient(pos);
                box.Parent = this;
                box.Location = pos;
                box.BackColor = Color.Transparent;
            }
            var metronomeBoxes = new List<PictureBox> { MetronomeOn, MetronomeOff, MetronomeDown, MetronomeUp };
            foreach (var box in metronomeBoxes)
            {
                var pos = PointToScreen(box.Location);
                pos = PointToClient(pos);
                box.Parent = panelMetronome;
                box.Location = pos;
                box.BackColor = Color.Transparent;
            }
            var position = PointToScreen(lblTempo.Location);
            position = PointToClient(position);
            lblTempo.Parent = panelMetronome;
            lblTempo.Location = position;
            lblTempo.BackColor = Color.Transparent;
        }

        private void cboKits_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (cboKits.SelectedIndex == -1)
            {
                ActiveDrumKit = "";
                if (audioInitialized) drumSamples.Dispose();
                return;
            }
            ActiveDrumKit = DrumKits[cboKits.SelectedIndex] + "\\";
            LoadDrumKits();
        }

        private void LoadDrumKits()
        {
            if (!audioInitialized || closing || string.IsNullOrEmpty(ActiveDrumKit)) return;
            var samples = new[]
            {
                "snare", "flam", "tom_yellow", "tom_blue", "tom_green",
                "hihat_open", "hihat_closed", "ride", "crash", "kick",
                doubleBassPedal.Checked ? "kick" : "hihat_kick"
            };
            var errors = new List<string>();
            for (int i = 0; i < samples.Length; i++)
            {
                var error = drumSamples.ReplacePad(i, Path.Combine(ActiveDrumKit, samples[i] + ".wav"));
                if (error != null) errors.Add(error);
            }
            UpdateDrumVolume(false, true);
            if (errors.Count != 0)
                MessageBox.Show("Some samples could not be loaded:\n" + string.Join("\n", errors),
                    AppName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        private void PlaySample(int index, int velocity = 127)
        {
            if (closing) return;
            STATE_INPUT[index] = true;
            try
            {
                // Apply the option at the audio boundary, regardless of the source of
                // the hit. Keep its logical pad index unchanged for release handling.
                int sampleIndex = ResolveDrumSampleIndex(index, forceClosedHihat.Checked);
                if (audioInitialized) drumSamples.Play(sampleIndex, hitVelocityControlsSampleVolume.Checked, velocity);
            }
            catch (Exception ex)
            {
                if ((DateTime.UtcNow - lastDrumError).TotalSeconds >= 5)
                {
                    lastDrumError = DateTime.UtcNow;
                    Trace.WriteLine(ex);
                }
            }
            UpdateDrumHits(index);
        }

        private static int ResolveDrumSampleIndex(int index, bool forceClosed)
        {
            return forceClosed && index == (int)DrumPad.HiHatOpen
                ? (int)DrumPad.HiHatClosed
                : index;
        }

        private DrumControllerProfile SelectedControllerProfile()
        {
            if (pS3EKit.Checked) return DrumControllerProfile.PS3EKit;
            if (pS3GH5Kit.Checked) return DrumControllerProfile.PS3GH5Kit;
            if (rockBand1.Checked) return DrumControllerProfile.RockBand1;
            if (rockBand4.Checked) return DrumControllerProfile.RockBand4;
            if (pS4RB4.Checked) return DrumControllerProfile.PS4RB4;
            if (pcStageTour.Checked) return DrumControllerProfile.StageTour;
            return DrumControllerProfile.RockBand2;
        }

        private void EnsureDrumInputSource()
        {
            if (closing) return;
            var profile = SelectedControllerProfile();
            if (drumInputSource != null && configuredControllerPlayer == drumUserIndex &&
                configuredControllerProfile == profile) return;
            ResetControllerInput();
            lastControllerDiagnostic = null;
            drumInputSource?.Dispose();
            // Additional transports (e.g. a native HID drum kit) can be selected here.
            drumInputSource = new XInputDrumSource(drumUserIndex, profile);
            configuredControllerPlayer = drumUserIndex;
            configuredControllerProfile = profile;
        }

        private void ReportControllerError(Exception ex)
        {
            if ((DateTime.UtcNow - lastControllerError).TotalSeconds < 5) return;
            lastControllerError = DateTime.UtcNow;
            Trace.WriteLine(ex);
        }

        private void ResetControllerInput()
        {
            int releases = controllerTracker.Reset();
            controllerFrame.Clear();
            ReleaseControllerPads(releases);
        }

        private void ReleaseControllerPads(int releases)
        {
            for (int i = 0; i < DRUM_PARTS; i++)
            {
                if ((releases & (1 << i)) == 0) continue;
                STATE_INPUT[i] = false;
                UpdateDrumHits(i);
            }
        }

        private void SetControllerConnected(bool connected)
        {
            string status = connected ? "Connected" : "Disconnected";
            if (lblConnect.Text != status) lblConnect.Text = status;
            lblConnect.ForeColor = connected ? Color.LawnGreen : Color.Firebrick;
            DrumsTimer.Enabled = connected && !customizeLayout.Checked && !closing;
            debugDrumInput.Enabled = connected;
            lblDebug.Visible = connected && debugDrumInput.Checked;
            if (!connected)
            {
                ResetControllerInput();
                // Preserve the user's debug preference through reconnection.
                lastControllerDiagnostic = null;
                lblDebug.Text = "DEBUG = Disconnected";
            }
        }

        private void ConnectionTimer_Tick(object sender, EventArgs e)
        {
            if (closing || customizeLayout.Checked) return;
            try
            {
                EnsureDrumInputSource();
                for (int i = 0; i < connectedXInputSlots.Length; i++)
                    connectedXInputSlots[i] = XInputDrumSource.IsSlotConnected(i);
                player1.Enabled = stageKitPlayer1.Enabled = connectedXInputSlots[0];
                player2.Enabled = stageKitPlayer2.Enabled = connectedXInputSlots[1];
                player3.Enabled = stageKitPlayer3.Enabled = connectedXInputSlots[2];
                player4.Enabled = stageKitPlayer4.Enabled = connectedXInputSlots[3];
                turnOff.Enabled = turnOffAll.Enabled = connectedXInputSlots.Any(value => value);
                if (activeStageKitIndex >= 0 && !connectedXInputSlots[activeStageKitIndex])
                {
                    stageKit = null;
                    activeStageKitIndex = -1;
                    ledDisplay = new LedDisplay();
                }
                SetControllerConnected(drumInputSource is XInputDrumSource
                    ? connectedXInputSlots[drumUserIndex]
                    : drumInputSource != null && drumInputSource.IsConnected);
            }
            catch (Exception ex)
            {
                ReportControllerError(ex);
                SetControllerConnected(false);
            }
        }

        private void ChangeKit(bool previous)
        {
            if (cboKits.Items.Count < 2) return;
            if (previous && cboKits.SelectedIndex > 0)
            {
                cboKits.SelectedIndex--;
            }
            else if (!previous && cboKits.SelectedIndex + 1 < cboKits.Items.Count)
            {
                cboKits.SelectedIndex++;
            }
        }

        public void UpdateDrumVolume(bool lower, bool config = false)
        {
            if (!config)
            {
                if (lower && DrumVolume > 0.0)
                {
                    DrumVolume = Math.Round(DrumVolume - 0.02, 2);
                }
                else if (!lower && DrumVolume < 1.0)
                {
                    DrumVolume = Math.Round(DrumVolume + 0.02, 2);
                }
            }
            if (DrumVolume < 0.00)
            {
                DrumVolume = 0.00;
            }
            else if (DrumVolume > 1.00)
            {
                DrumVolume = 1.00;
            }
            lblDrumVolume.Text = "Drum Volume: " + (DrumVolume * 100);
            if (audioInitialized) drumSamples.SetMasterVolume(DrumVolume);
        }

        public void UpdateTrackVolume()
        {
            if (TrackVolume < 0.00)
            {
                TrackVolume = 0.00;
            }
            else if (TrackVolume > 1.00)
            {
                TrackVolume = 1.00;
            }
            lblTrackVolume.Text = "Track Volume: " + (TrackVolume * 100);
            if (Bass.BASS_ChannelIsActive(BassMixer) != BASSActive.BASS_ACTIVE_PAUSED &&
                Bass.BASS_ChannelIsActive(BassMixer) != BASSActive.BASS_ACTIVE_PLAYING)
            {
                return;
            }
            if (BassMixer != 0)
                Bass.BASS_ChannelSetAttribute(BassMixer, BASSAttribute.BASS_ATTRIB_VOL, (float)TrackVolume);
        }

        private void DrumsTimer_Tick(object sender, EventArgs e)
        {
            if (closing || customizeLayout.Checked) return;
            try
            {
                EnsureDrumInputSource();
                if (drumInputSource == null || !drumInputSource.TryRead(controllerFrame))
                {
                    SetControllerConnected(false);
                    return;
                }
                if (forceClosedHihat.Checked) controllerFrame.ForceClosedHiHat();
                if (debugDrumInput.Checked)
                {
                    if (drumInputSource.HasDiagnosticActivity)
                        lastControllerDiagnostic = drumInputSource.GetDiagnosticText(controllerFrame);
                    var debug = lastControllerDiagnostic ?? drumInputSource.GetDiagnosticText(controllerFrame);
                    if (lblDebug.Text != debug) lblDebug.Text = debug;
                }

                var changes = controllerTracker.Advance(controllerFrame);
                // Preserve priority for simultaneous navigation presses.
                if ((changes.Navigation & DrumNavigation.PreviousKit) != 0) ChangeKit(true);
                else if ((changes.Navigation & DrumNavigation.NextKit) != 0) ChangeKit(false);
                else if ((changes.Navigation & DrumNavigation.VolumeUp) != 0) UpdateDrumVolume(false);
                else if ((changes.Navigation & DrumNavigation.VolumeDown) != 0) UpdateDrumVolume(true);
                else if ((changes.Navigation & DrumNavigation.PlayPause) != 0) btnPlay.PerformClick();

                // Release before playing: open/closed hi-hat and snare/flam
                // share picture boxes, so a release must not erase a new hit.
                ReleaseControllerPads(changes.Releases);
                for (int i = 0; i < DRUM_PARTS; i++)
                    if ((changes.Hits & (1 << i)) != 0)
                        PlaySample(i, controllerFrame.Velocity(i));
            }
            catch (Exception ex)
            {
                ReportControllerError(ex);
            }
        }

        private void UpdateDrumHits(int index)
        {
            Controls.SetChildIndex(DrumKitComponents[index], 2);
            DrumKitComponents[index].Image = STATE_INPUT[index] ? DrumKitResources[index] : null;
            try { UpdateStageKitLights(index, STATE_INPUT[index]); }
            catch (Exception ex) { ReportControllerError(ex); }
        }

        private void UpdateStageKitLights(int index, bool state)
        {
            if (stageKitDisabled.Checked || !connectedXInputSlots[stageKitIndex]) return;
            if (stageKit == null || activeStageKitIndex != stageKitIndex)
            {
                StopStageKit();
                stageKit = new StageKitController(stageKitIndex + 1);
                activeStageKitIndex = stageKitIndex;
            }
            switch (index)
            {
                case 0:
                    stageKit.DisplayRedAll(ref ledDisplay, state);
                    break;
                case 1:
                    stageKit.DisplayRedAll(ref ledDisplay, state);
                    stageKit.DisplayYellowAll(ref ledDisplay, state);
                    break;
                case 2:
                case 5:
                case 6:
                    stageKit.DisplayYellowAll(ref ledDisplay, state);
                    break;
                case 3:
                case 7:
                    stageKit.DisplayBlueAll(ref ledDisplay, state);
                    break;
                case 4:
                case 8:
                    stageKit.DisplayGreenAll(ref ledDisplay, state);
                    break;
                case 9:
                    if (state)
                    {
                        stageKit.TurnStrobeOn(StrobeSpeed.Slow);
                    }
                    else
                    {
                        stageKit.TurnStrobeOff();
                    }
                    break;
                case 10:
                    if (doubleBassPedal.Checked)
                    {
                        goto case 9;
                    }
                    goto case 6;
            }
        }

        private void turnOff_Click(object sender, EventArgs e)
        {
            try
            {
                if (player1.Checked)
                {
                    XInputDrumSource.TurnOff(0);
                }
                else if (player2.Checked)
                {
                    XInputDrumSource.TurnOff(1);
                }
                else if (player3.Checked)
                {
                    XInputDrumSource.TurnOff(2);
                }
                else if (player4.Checked)
                {
                    XInputDrumSource.TurnOff(3);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show("There was an error:\n" + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void turnOffAll_Click(object sender, EventArgs e)
        {
            for (var i = 0; i < 4; i++)
            {
                if (!connectedXInputSlots[i]) continue;
                try
                {
                    XInputDrumSource.TurnOff(i);
                }
                catch (Exception ex)
                {
                    MessageBox.Show("There was an error:\n" + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        private void UncheckAllPlayers()
        {
            player1.Checked = false;
            player2.Checked = false;
            player3.Checked = false;
            player4.Checked = false;
        }

        private void player1_Click(object sender, EventArgs e)
        {
            UncheckAllPlayers();
            player1.Checked = true;
            if (stageKitPlayer1.Checked)
            {
                stageKitPlayer2_Click(sender, e);
            }
            drumUserIndex = 0;
            if (initializationComplete) EnsureDrumInputSource();
        }

        private void player2_Click(object sender, EventArgs e)
        {
            UncheckAllPlayers();
            player2.Checked = true;
            if (stageKitPlayer2.Checked)
            {
                stageKitPlayer1_Click(sender, e);
            }
            drumUserIndex = 1;
            if (initializationComplete) EnsureDrumInputSource();
        }

        private void player3_Click(object sender, EventArgs e)
        {
            UncheckAllPlayers();
            player3.Checked = true;
            if (stageKitPlayer3.Checked)
            {
                stageKitPlayer1_Click(sender, e);
            }
            drumUserIndex = 2;
            if (initializationComplete) EnsureDrumInputSource();
        }

        private void player4_Click(object sender, EventArgs e)
        {
            UncheckAllPlayers();
            player4.Checked = true;
            if (stageKitPlayer4.Checked)
            {
                stageKitPlayer1_Click(sender, e);
            }
            drumUserIndex = 3;
            if (initializationComplete) EnsureDrumInputSource();
        }

        private void picHitYC_MouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            if (customizeLayout.Checked)
            {
                ((PictureBox)sender).Cursor = Cursors.NoMove2D;
                return;
            }
            PlaySample(forceClosedHihat.Checked || (!doubleBassPedal.Checked && STATE_INPUT[Drumkit.HiHatPedal])
                ? Drumkit.HiHatClosed
                : Drumkit.HiHatOpen);
        }

        private void picHitSnare_MouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            if (customizeLayout.Checked)
            {
                ((PictureBox)sender).Cursor = Cursors.NoMove2D;
                return;
            }
            PlaySample(Drumkit.Snare);
        }

        private void picHitYT_MouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            if (customizeLayout.Checked)
            {
                ((PictureBox)sender).Cursor = Cursors.NoMove2D;
                return;
            }
            PlaySample(Drumkit.TomYellow);
        }

        private void picHitBT_MouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            if (customizeLayout.Checked)
            {
                ((PictureBox)sender).Cursor = Cursors.NoMove2D;
                return;
            }
            PlaySample(Drumkit.TomBlue);
        }

        private void picHitGT_MouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            if (customizeLayout.Checked)
            {
                ((PictureBox)sender).Cursor = Cursors.NoMove2D;
                return;
            }
            PlaySample(Drumkit.TomGreen);
        }

        private void picHitBC_MouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            if (customizeLayout.Checked)
            {
                ((PictureBox)sender).Cursor = Cursors.NoMove2D;
                return;
            }
            PlaySample(Drumkit.Ride);
        }

        private void picHitGC_MouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            if (customizeLayout.Checked)
            {
                ((PictureBox)sender).Cursor = Cursors.NoMove2D;
                return;
            }
            PlaySample(Drumkit.Crash);
        }

        private void picHitRPedal_MouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            if (customizeLayout.Checked)
            {
                ((PictureBox)sender).Cursor = Cursors.NoMove2D;
                return;
            }
            PlaySample(Drumkit.KickPedal);
        }

        private void picHitYC_MouseUp(object sender, MouseEventArgs e)
        {
            ((PictureBox)sender).Cursor = Cursors.Hand;
            if (customizeLayout.Checked) return;
            ((PictureBox)sender).Image = null;
            ActiveControl = null;
            var index = Convert.ToInt16(((PictureBox)sender).Tag);
            switch (index)
            {
                case 0:
                case 1:
                    STATE_INPUT[0] = false;
                    STATE_INPUT[1] = false;
                    break;
                case 5:
                case 6:
                    STATE_INPUT[5] = false;
                    STATE_INPUT[6] = false;
                    break;
                default:
                    STATE_INPUT[index] = false;
                    break;
            }
            UpdateStageKitLights(index, STATE_INPUT[index]);
        }

        private void picHitLPedal_MouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            if (customizeLayout.Checked)
            {
                ((PictureBox)sender).Cursor = Cursors.NoMove2D;
                return;
            }
            PlaySample(Drumkit.HiHatPedal);
        }

        private void frmMain_Shown(object sender, EventArgs e)
        {
            if (!audioInitialized)
            {
                MessageBox.Show(initializationError ?? "Audio initialization failed.", AppName,
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
                Close();
                return;
            }
            try
            {
                var drumKitsPath = Application.StartupPath + "\\kits\\";
                var kits = Directory.GetDirectories(drumKitsPath);
                if (kits.Any())
                {
                    DrumKits = kits.ToList();
                    DrumKits.Sort();
                    foreach (var kit in DrumKits)
                    {
                        cboKits.Items.Add(kit.Replace(drumKitsPath, ""));
                    }
                    cboKits.Enabled = true;
                }
                LoadConfig();
                FixImageTransparency();
                UpdateTrackStyle();
                Controls.SetChildIndex(panelControls, 1);
                Controls.SetChildIndex(menuStrip, 1);
                initializationComplete = true;
                ConnectionTimer.Enabled = true;
                updater.RunWorkerAsync();
                if (EmulatorFiles.All(file => File.Exists(Application.StartupPath + "\\emu\\" + file))) return;
                MessageBox.Show("One or more of the required emulator files are missing, will not be able to work with Wii or PS3 drums!",
                    AppName, MessageBoxButtons.OK, MessageBoxIcon.Error);
                pS3EKit.Enabled = false;
                if (!pS3EKit.Checked) return;
                rockBand2.Checked = true;
                UpdateDrumKit();
            }
            catch (Exception ex)
            {
                initializationComplete = false;
                Trace.WriteLine(ex);
                MessageBox.Show("Error starting Rok Drummer: " + ex.Message, AppName,
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
                Close();
            }
        }

        private void frmMain_FormClosing(object sender, FormClosingEventArgs e)
        {
            if (songPreparer.IsBusy)
            {
                MessageBox.Show("Please wait for the current process to finish", AppName,
                    MessageBoxButtons.OK, MessageBoxIcon.Exclamation);
                e.Cancel = true;
                return;
            }
            if (initializationComplete && !SaveLayout())
            {
                e.Cancel = true;
                return;
            }
            closing = true;
            if (initializationComplete)
            {
                try { SaveConfig(); }
                catch (Exception ex) { Trace.WriteLine(ex); }
            }
            DisposeOwnedResources();
        }

        private void DisposeOwnedResources()
        {
            if (resourcesDisposed) return;
            resourcesDisposed = true;
            closing = true;
            ConnectionTimer.Stop();
            DrumsTimer.Stop();
            try { drumInputSource?.Dispose(); }
            catch (Exception ex) { ReportControllerError(ex); }
            drumInputSource = null;
            PlaybackTimer.Stop();
            Metronome.Stop();
            StopStageKit();
            if (audioInitialized)
            {
                try
                {
                    StopBASS();
                    drumSamples.Dispose();
                    FreeStream(ref STREAM_METRONOME);
                    FreeStream(ref STREAM_METRONOME_BEAT);
                }
                catch (Exception ex) { Trace.WriteLine(ex); }
                finally
                {
                    Bass.BASS_Free();
                    audioInitialized = false;
                }
            }
            nautilus.PlayingSongOggData = Array.Empty<byte>();
            DisposeHighwayCache();
            picTrack.Image = null;
            BackgroundImage = null;
            panelControls.BackgroundImage = null;
            panelMetronome.BackgroundImage = null;
            foreach (var box in DrumKitComponents.Distinct()) box.Image = null;
            var images = new HashSet<Image>(DrumKitResources.Where(image => image != null));
            foreach (var image in new[] { RESOURCE_BACKGROUND, RESOURCE_PANEL, RESOURCE_TRACK,
                RESOURCE_TRACK_SOLO, RESOURCE_METRONOME, RESOURCE_SNARE, RESOURCE_TOM_Y,
                RESOURCE_TOM_B, RESOURCE_TOM_G, RESOURCE_TOM_OD, RESOURCE_CYMBAL_Y,
                RESOURCE_CYMBAL_B, RESOURCE_CYMBAL_G, RESOURCE_CYMBAL_OD })
                if (image != null) images.Add(image);
            foreach (var image in images) image.Dispose();
        }

        private void StopStageKit()
        {
            var previous = stageKit;
            stageKit = null;
            activeStageKitIndex = -1;
            ledDisplay = new LedDisplay();
            if (previous == null) return;
            try { previous.TurnAllOff(); }
            catch (Exception ex) { ReportControllerError(ex); }
        }

        private void aboutToolStripMenuItem_Click(object sender, EventArgs e)
        {
            var version = GetAppVersion();
            var message = AppName + "\nVersion: " + version +
                          "\n© Nemo, 2015-2026\nDedicated to the rhythm community\nCreated for the hell of it, don't expect too much from it!\n\n";
            var credits = Tools.ReadHelpFile("credits");
            MessageBox.Show(message + credits, "About", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private void playAlongMode_Click(object sender, EventArgs e)
        {
            Width = playAlongMode.Checked ? EXTENDED_WIDTH : NORMAL_WIDTH;
            StopEverything();
        }

        private sealed class UpdateWebClient : WebClient
        {
            protected override WebRequest GetWebRequest(Uri address)
            {
                var request = base.GetWebRequest(address);
                request.Timeout = 10000;
                if (request is HttpWebRequest http) http.ReadWriteTimeout = 10000;
                return request;
            }
        }

        private void updater_DoWork(object sender, System.ComponentModel.DoWorkEventArgs e)
        {
            using (var client = new UpdateWebClient())
                e.Result = client.DownloadString("https://nemosnautilus.com/drums/update.txt");
        }

        private void updater_RunWorkerCompleted(object sender, System.ComponentModel.RunWorkerCompletedEventArgs e)
        {
            if (closing || IsDisposed) return;
            bool manual = showUpdateMessage;
            showUpdateMessage = false;
            try
            {
                if (e.Cancelled) return;
                if (e.Error != null) throw e.Error;
                var thisVersion = GetAppVersion();
                string newName, newVersion, releaseDate, link;
                var changeLog = new List<string>();
                using (var sr = new StringReader((string)e.Result))
                {
                    var line = sr.ReadLine();
                    if (string.IsNullOrWhiteSpace(line) || line.IndexOf("html", StringComparison.OrdinalIgnoreCase) >= 0)
                        throw new InvalidDataException("Invalid update response.");
                    newName = Tools.GetConfigString(line);
                    newVersion = "v" + Tools.GetConfigString(sr.ReadLine());
                    releaseDate = Tools.GetConfigString(sr.ReadLine());
                    link = Tools.GetConfigString(sr.ReadLine());
                    sr.ReadLine(); // Change Log header
                    while (sr.Peek() >= 0) changeLog.Add(sr.ReadLine());
                }
                if (!Version.TryParse(thisVersion.TrimStart('v'), out var current) ||
                    !Version.TryParse(newVersion.TrimStart('v'), out var latest))
                    throw new InvalidDataException("Invalid update version.");
                if (latest <= current)
                {
                    if (manual)
                        MessageBox.Show(latest == current ? "You have the latest version" :
                            "You have a newer version (" + thisVersion + ") than what is on the server (" + newVersion + "). " +
                            "No update needed.",
                            AppName, MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                using (var form = new Updater())
                {
                    form.SetInfo(AppName, thisVersion, newName, newVersion, releaseDate, link, changeLog);
                    form.ShowDialog(this);
                }
            }
            catch (Exception ex)
            {
                Trace.WriteLine(ex);
                if (manual)
                    MessageBox.Show("Unable to check for updates: " + ex.Message, AppName,
                        MessageBoxButtons.OK, MessageBoxIcon.Exclamation);
            }
        }

        private void playAlongMode_CheckedChanged(object sender, EventArgs e)
        {
            var visible = playAlongMode.Checked;
            lblTrackVolume.Visible = visible;
            UpdateDrumMuteAvailability();
            showChartSelection.Enabled = visible;
            autoPlayWithChart.Enabled = visible;
            if (!playAlongMode.Checked)
            {
                panelCharts.Visible = false;
            }
        }

        private void lblTrackVolume_MouseClick(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            var Volume = new Volume(this, Cursor.Position, true);
            Volume.Show();
        }

        private void lblDrumVolume_MouseClick(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            var Volume = new Volume(this, Cursor.Position);
            Volume.Show();
        }

        private void btnLoad_Click(object sender, EventArgs e)
        {
            if (customizeLayout.Checked)
            {
                MessageBox.Show("Can't do that while customizing the layout", AppName, MessageBoxButtons.OK,
                    MessageBoxIcon.Exclamation);
                return;
            }
            var ofd = new OpenFileDialog
            {
                Title = "Open Rock Band or Clone Hero / YARG song",
                Filter = "All song files (*.*)|*.*|Clone Hero / YARG song.ini|song.ini|Chart files|*.mid;*.midi;*.chart|Xbox 360 packages|*.con",
                InitialDirectory = Environment.CurrentDirectory
            };
            if (ofd.ShowDialog() != DialogResult.OK) return;
            if (string.IsNullOrEmpty(ofd.FileName) || !File.Exists(ofd.FileName)) return;
            BeginSongLoad(ofd.FileName);
        }

        private void BeginSongLoad(string path)
        {
            if (songPreparer.IsBusy) return;
            if (string.IsNullOrWhiteSpace(path) || (!File.Exists(path) && !Directory.Exists(path)))
            {
                MessageBox.Show("Please select a Rock Band package, song.ini, notes.mid, notes.chart, or song folder.", AppName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            StopEverything();
            panelCharts.Visible = false;
            picWorking.Visible = true;
            btnLoad.Enabled = false;
            lblStatus.Text = "Loading song...";
            songPreparer.RunWorkerAsync(path);
        }

        private void songPreparer_DoWork(object sender, System.ComponentModel.DoWorkEventArgs e)
        {
            var path = (string)e.Argument;
            e.Result = FolderSongLoader.IsFolderSong(path) ? FolderSongLoader.Load(path) : CONLoader.Load(path);
        }

        private void songPreparer_RunWorkerCompleted(object sender, System.ComponentModel.RunWorkerCompletedEventArgs e)
        {
            if (closing || IsDisposed) return;
            picWorking.Visible = false;
            btnLoad.Enabled = true;
            if (e.Cancelled) { lblStatus.Text = NothingLoaded; return; }
            if (e.Error != null)
            {
                Debug.WriteLine(e.Error);
                lblStatus.Text = NothingLoaded;
                MessageBox.Show(e.Error.Message, AppName, MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            var loaded = e.Result as LoadedConSong;
            if (loaded == null)
            {
                lblStatus.Text = NothingLoaded;
                return;
            }
            Parser = loaded.Parser;
            MIDITools = loaded.Midi;
            folderSong = loaded.FolderSong;
            nautilus.PlayingSongOggData = loaded.AudioData ?? Array.Empty<byte>();
            UpdateDrumMuteAvailability();
            SongArtist = loaded.Metadata.Artist;
            SongTitle = loaded.Metadata.Name;
            SongLengthDouble = loaded.DurationSeconds;
            SongLength = Parser.GetSongDuration(SongLengthDouble);
            PlaybackSeconds = 0;

            availableDrumCharts.Clear();
            cboCharts.Items.Clear();
            foreach (var chart in new[] { MIDITools.MIDI_Chart.DrumsX, MIDITools.MIDI_Chart.DrumsH,
                MIDITools.MIDI_Chart.DrumsM, MIDITools.MIDI_Chart.DrumsE })
            {
                if (chart.ChartedNotes.Count == 0) continue;
                availableDrumCharts.Add(chart);
                cboCharts.Items.Add(chart.Name + " (" + chart.ChartedNotes.Count + " notes)");
            }
            cboCharts.SelectedIndex = 0;
            panelCharts.Visible = showChartSelection.Checked && playAlongMode.Checked;
            MetronomeTempo = (int)MIDITools.MIDI_Chart.AverageBPM;
            UpdateMetronome();
            picTrack.Focus();
            picTrack.Invalidate();
            lblStatus.Text = "[Ready] \"" + SongTitle + "\" by " + SongArtist;
            lblTime.Text = "0:00 / " + SongLength;
            btnPlay.Enabled = true;
            foreach (var warning in Parser.ParseWarnings) Debug.WriteLine(warning);
        }

        private void btnPlay_Click(object sender, EventArgs e)
        {
            try
            {
                switch (Bass.BASS_ChannelIsActive(BassMixer))
                {
                    case BASSActive.BASS_ACTIVE_PLAYING:
                        StopPlayback(true);
                        UpdateTime();
                        StopStageKit();
                        break;
                    case BASSActive.BASS_ACTIVE_PAUSED:
                        CheckBass(Bass.BASS_ChannelPlay(BassMixer, false), "Resuming playback");
                        PlaybackTimer.Enabled = true;
                        btnPlay.Text = "Pause";
                        toolTip1.SetToolTip(btnPlay, "Pause");
                        lblStatus.Text = "[Playing] \"" + SongTitle + "\" by " + SongArtist;
                        break;
                    default:
                        StartPlayback();
                        break;
                }
            }
            catch (Exception ex)
            {
                HandlePlaybackFailure(ex);
                return;
            }
            if (BassMixer != 0) btnStop.Enabled = true;
        }

        private void DoPracticeSessions()
        {
            if (!MIDITools.PracticeSessions.Any())
            {
                lblSection.Text = "";
                return;
            }
            var section = GetCurrentSection(GetCorrectedTime());
            if (lblSection.Text != section) lblSection.Text = section;
        }

        private string GetCurrentSection(double time)
        {
            var curr_session = "";
            foreach (var session in MIDITools.PracticeSessions.TakeWhile(session => session.SectionStart <= time))
            {
                curr_session = session.SectionName;
            }
            return curr_session;
        }

        private double GetCorrectedTime()
        {
            return PlaybackSeconds - ((double)BassBuffer / 1000) - (folderSong?.ChartDelaySeconds ?? 0.0);
        }

        private void PlaybackTimer_Tick(object sender, EventArgs e)
        {
            try
            {
                if (Bass.BASS_ChannelIsActive(BassMixer) == BASSActive.BASS_ACTIVE_PLAYING)
                {
                    // the stream is still playing...
                    var pos = Bass.BASS_ChannelGetPosition(BassStream); // position in bytes
                    CheckBass(pos >= 0, "Reading playback position");
                    var seconds = Bass.BASS_ChannelBytes2Seconds(BassStream, pos);
                    CheckBass(seconds >= 0 && !double.IsInfinity(seconds) && !double.IsNaN(seconds), "Reading playback time");
                    PlaybackSeconds = seconds;
                    DrawVisuals();
                    UpdateTime();
                    DoPracticeSessions();
                }
                else
                {
                    StopPlayback();
                    UpdateTime();
                }
            }
            catch (Exception ex)
            {
                HandlePlaybackFailure(ex);
            }
        }

        private void HandlePlaybackFailure(Exception ex)
        {
            Trace.WriteLine(ex);
            PlaybackTimer.Enabled = false;
            StopPlayback();
            UpdateTime();
            MessageBox.Show(ex.Message, AppName, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }

        private void StartPlayback()
        {
            if (!audioInitialized || closing) return;
            if (folderSong == null && (nautilus.PlayingSongOggData == null || nautilus.PlayingSongOggData.Length == 0)) return;
            try
            {
                StopBASS();
                if (folderSong != null)
                {
                    if (PlaybackSeconds >= SongLengthDouble) PlaybackSeconds = 0;
                    folderAudioSession = new FolderAudioSession(folderSong, Math.Max(0, PlaybackSeconds), silenceDrumsTrack.Checked);
                    BassMixer = folderAudioSession.Mixer;
                    BassStream = folderAudioSession.ClockStream;
                }
                else
                {
                    var audioPointer = nautilus.GetOggStreamIntPtr(false);
                    audioPointerAllocated = true;
                    BassStream = Bass.BASS_StreamCreateFile(audioPointer, 0L,
                        nautilus.PlayingSongOggData.Length, BASSFlag.BASS_STREAM_DECODE | BASSFlag.BASS_SAMPLE_FLOAT);
                    CheckBass(BassStream != 0, "Opening audio");
                    var info = Bass.BASS_ChannelGetInfo(BassStream);
                    CheckBass(info != null, "Reading audio channel information");
                    BassMixer = BassMix.BASS_Mixer_StreamCreate(info.freq, 2, BASSFlag.BASS_MIXER_END);
                    CheckBass(BassMixer != 0, "Creating stereo mixer");
                    CheckBass(BassMix.BASS_Mixer_StreamAddChannel(BassMixer, BassStream, BASSFlag.BASS_MIXER_MATRIX),
                        "Adding audio to mixer");
                    var matrix = Tools.GetChannelMatrix(Parser.Songs[0], info.chans,
                        (silenceDrumsTrack.Checked ? "" : "drums|") + "bass|guitar|vocals|keys|backing");
                    CheckBass(BassMix.BASS_Mixer_ChannelSetMatrix(BassStream, matrix), "Applying channel matrix");
                    double time = Math.Max(0, Math.Min(PlaybackSeconds, SongLengthDouble));
                    CheckBass(BassMix.BASS_Mixer_ChannelSetPosition(BassStream, Bass.BASS_ChannelSeconds2Bytes(BassStream, time)),
                        "Seeking audio");
                }
                CheckBass(Bass.BASS_ChannelSetAttribute(BassMixer, BASSAttribute.BASS_ATTRIB_VOL, (float)TrackVolume),
                    "Setting playback volume");
                CheckBass(Bass.BASS_ChannelPlay(BassMixer, true), "Starting playback");
                PlaybackTimer.Enabled = true;
                btnPlay.Text = "Pause";
                toolTip1.SetToolTip(btnPlay, "Pause");
                lblStatus.Text = "[Playing] \"" + SongTitle + "\" by " + SongArtist;
            }
            catch (Exception ex)
            {
                PlaybackTimer.Enabled = false;
                StopBASS();
                btnPlay.Text = "Play";
                toolTip1.SetToolTip(btnPlay, "Play");
                lblStatus.Text = "[Ready] \"" + SongTitle + "\" by " + SongArtist;
                MessageBox.Show(ex.Message, AppName, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private static void CheckBass(bool success, string operation)
        {
            if (!success) throw new InvalidOperationException(operation + ": " + Bass.BASS_ErrorGetCode());
        }
        private void StopPlayback(bool Pause = false)
        {
            PlaybackTimer.Enabled = false;
            if (Pause)
            {
                CheckBass(BassMixer != 0 && Bass.BASS_ChannelPause(BassMixer), "Pausing playback");
                lblStatus.Text = "[Paused] \"" + SongTitle + "\" by " + SongArtist;
            }
            else
            {
                StopBASS();
                PlaybackSeconds = 0;
                lblStatus.Text = "[Ready] \"" + SongTitle + "\" by " + SongArtist;
                lblSection.Text = "";
                for (var i = 0; i < DRUM_PARTS; i++)
                {
                    DrumKitComponents[i].Image = null;
                    STATE_INPUT[i] = false;
                }
                ResetPlayedNotes();
            }
            btnPlay.Text = "Play";
            toolTip1.SetToolTip(btnPlay, "Play");
            ResetHighwaySpectrum();
            picTrack.Invalidate();
        }

        private static void FreeStream(ref int handle)
        {
            if (handle == 0) return;
            int stream = handle;
            handle = 0;
            if (!Bass.BASS_StreamFree(stream))
                Trace.WriteLine("Freeing audio stream: " + Bass.BASS_ErrorGetCode());
        }

        private void StopBASS()
        {
            try
            {
                if (folderAudioSession != null)
                {
                    var session = folderAudioSession;
                    folderAudioSession = null;
                    BassMixer = BassStream = 0;
                    session.Dispose();
                }
                FreeStream(ref BassMixer);
                FreeStream(ref BassStream);
            }
            finally
            {
                if (audioPointerAllocated)
                {
                    nautilus.ReleaseStreamHandle(false);
                    audioPointerAllocated = false;
                }
            }
        }

        private void UpdateTime()
        {
            if (string.IsNullOrEmpty(SongLength))
            {
                lblTime.Invoke(new MethodInvoker(() => lblTime.Text = ""));
                return;
            }
            string time;
            if (PlaybackSeconds >= 3600)
            {
                var hours = (int)(PlaybackSeconds / 3600);
                var minutes = (int)((PlaybackSeconds - (hours * 3600)) / 60);
                var seconds = (int)(PlaybackSeconds - (hours * 3600) - (minutes * 60));
                time = hours + ":" + (minutes < 10 ? "0" : "") + minutes + ":" + (seconds < 10 ? "0" : "") + seconds;
            }
            else if (PlaybackSeconds >= 60)
            {
                var minutes = (int)(PlaybackSeconds / 60);
                var seconds = (int)(PlaybackSeconds - (minutes * 60));
                time = minutes + ":" + (seconds < 10 ? "0" : "") + seconds;
            }
            else
            {
                time = "0:" + (PlaybackSeconds < 10 ? "0" : "") + (int)PlaybackSeconds;
            }
            if (lblTime.InvokeRequired)
            {
                lblTime.Invoke(new MethodInvoker(() => lblTime.Text = time + " / " + SongLength));
            }
            else
            {
                lblTime.Text = time + " / " + SongLength;
            }
        }

        private void btnStop_Click(object sender, EventArgs e)
        {
            StopEverything();
        }

        private void StopEverything()
        {
            StopPlayback();
            StopStageKit();
            nautilus.PlayingSongOggData = Array.Empty<byte>();
            folderSong = null;
            UpdateDrumMuteAvailability();
            PlaybackSeconds = 0;
            SongLengthDouble = 0.0;
            SongLength = "";
            SongArtist = "";
            SongTitle = "";
            lblSection.Invoke(new MethodInvoker(() => lblSection.Text = ""));
            UpdateTime();
            picTrack.Invalidate();
            availableDrumCharts.Clear();
            ActiveChart = null;
            cboCharts.Invoke(new MethodInvoker(() => cboCharts.Items.Clear()));
            cboCharts.Invoke(new MethodInvoker(() => cboCharts.Text = ""));
            btnStop.Invoke(new MethodInvoker(() => btnStop.Enabled = false));
            btnPlay.Invoke(new MethodInvoker(() => btnPlay.Enabled = false));
            lblStatus.Invoke(new MethodInvoker(() => lblStatus.Text = NothingLoaded));
            MIDITools.Initialize();
        }

        private void UpdateDrumMuteAvailability()
        {
            silenceDrumsTrack.Enabled = playAlongMode.Checked && (folderSong == null || folderSong.CanMuteDrums);
        }

        private void silenceDrumsTrack_Click(object sender, EventArgs e)
        {
            if (string.IsNullOrEmpty(SongArtist) || string.IsNullOrEmpty(SongTitle)) return;
            try
            {
                if (folderSong != null)
                {
                    folderAudioSession?.SetDrumsMuted(folderSong.CanMuteDrums && silenceDrumsTrack.Checked);
                }
                else if (BassStream != 0 && BassMixer != 0)
                {
                    var info = Bass.BASS_ChannelGetInfo(BassStream);
                    if (info == null) return;
                    var matrix = Tools.GetChannelMatrix(Parser.Songs[0], info.chans,
                        (silenceDrumsTrack.Checked ? "" : "drums|") + "bass|guitar|vocals|keys|backing");
                    CheckBass(BassMix.BASS_Mixer_ChannelSetMatrix(BassStream, matrix), "Setting drum mute");
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, AppName, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
        private void HandleDragEnter(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
                e.Effect = DragDropEffects.All;
        }

        private void HandleDragDrop(object sender, DragEventArgs e)
        {
            if (customizeLayout.Checked)
            {
                MessageBox.Show("Can't do that while customizing the layout", AppName, MessageBoxButtons.OK, MessageBoxIcon.Exclamation);
                return;
            }
            var files = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (files == null || files.Length == 0 || songPreparer.IsBusy) return;
            if (!playAlongMode.Checked)
            {
                playAlongMode.Checked = true;
                playAlongMode_Click(null, null);
            }
            BeginSongLoad(files[0]);
        }

        private void checkForUpdates_Click(object sender, EventArgs e)
        {
            showUpdateMessage = true;
            if (!updater.IsBusy) updater.RunWorkerAsync();
        }

        private void howToUse_Click(object sender, EventArgs e)
        {
            var message = Tools.ReadHelpFile("drum");
            var help = new HelpForm(AppName + " - Help", message, true);
            help.ShowDialog();
        }

        private void NotifyTray_MouseDoubleClick(object sender, MouseEventArgs e)
        {
            if (WindowState == FormWindowState.Minimized)
            {
                Show();
                WindowState = FormWindowState.Normal;
            }
            else
            {
                WindowState = FormWindowState.Minimized;
            }
        }

        private void frmMain_Resize(object sender, EventArgs e)
        {
            if (WindowState != FormWindowState.Minimized) return;
            NotifyTray.ShowBalloonTip(250);
            Hide();
        }

        private void frmMain_KeyDown(object sender, KeyEventArgs e)
        {
            var pressed = e.KeyCode;
            if (pressed == KEY_SNARE && !STATE_INPUT[Drumkit.Snare])
            {
                PlaySample(Drumkit.Snare);
            }
            else if (pressed == KEY_FLAM && !STATE_INPUT[Drumkit.Flam])
            {
                PlaySample(Drumkit.Flam);
            }
            else if (pressed == KEY_TOM_Y && !STATE_INPUT[Drumkit.TomYellow] && !pS3GH5Kit.Checked)
            {
                PlaySample(Drumkit.TomYellow);
            }
            else if (pressed == KEY_TOM_B && !STATE_INPUT[Drumkit.TomBlue])
            {
                PlaySample(Drumkit.TomBlue);
            }
            else if (pressed == KEY_TOM_G && !STATE_INPUT[Drumkit.TomGreen])
            {
                PlaySample(Drumkit.TomGreen);
            }
            else if (pressed == KEY_HIHAT)
            {
                if ((forceClosedHihat.Checked || (!doubleBassPedal.Checked && STATE_INPUT[Drumkit.HiHatPedal])) &&
                    !STATE_INPUT[Drumkit.HiHatClosed])
                {
                    PlaySample(Drumkit.HiHatClosed);
                }
                else if ((!forceClosedHihat.Checked && (doubleBassPedal.Checked || !STATE_INPUT[Drumkit.HiHatPedal]) &&
                          !STATE_INPUT[Drumkit.HiHatOpen]))
                {
                    PlaySample(Drumkit.HiHatOpen);
                }
            }
            else if (pressed == KEY_RIDE && !STATE_INPUT[Drumkit.Ride] && !pS3GH5Kit.Checked)
            {
                PlaySample(Drumkit.Ride);
            }
            else if (pressed == KEY_CRASH && !STATE_INPUT[Drumkit.Crash])
            {
                PlaySample(Drumkit.Crash);
            }
            else if (pressed == KEY_KICK_PEDAL && !STATE_INPUT[Drumkit.KickPedal])
            {
                PlaySample(Drumkit.KickPedal);
            }
            else if (pressed == KEY_HIHAT_PEDAL && !STATE_INPUT[Drumkit.HiHatPedal] && !pS3GH5Kit.Checked)
            {
                PlaySample(Drumkit.HiHatPedal);
            }
            else if (pressed == KEY_NEXT_KIT)
            {
                ChangeKit(false);
            }
            else if (pressed == KEY_PREV_KIT)
            {
                ChangeKit(true);
            }
            else if (pressed == KEY_VOLUME_UP)
            {
                UpdateDrumVolume(false);
            }
            else if (pressed == KEY_VOLUME_DOWN)
            {
                UpdateDrumVolume(true);
            }
        }

        private void frmMain_KeyUp(object sender, KeyEventArgs e)
        {
            var index = -1;
            var released = e.KeyCode;
            if (released == KEY_SNARE)
            {
                index = Drumkit.Snare;
            }
            else if (released == KEY_FLAM)
            {
                index = Drumkit.Flam;
            }
            else if (released == KEY_TOM_Y && !pS3GH5Kit.Checked)
            {
                index = Drumkit.TomYellow;
            }
            else if (released == KEY_TOM_B)
            {
                index = Drumkit.TomBlue;
            }
            else if (released == KEY_TOM_G)
            {
                index = Drumkit.TomGreen;
            }
            else if (released == KEY_HIHAT)
            {
                STATE_INPUT[Drumkit.HiHatClosed] = false;
                UpdateDrumHits(Drumkit.HiHatClosed);
                index = Drumkit.HiHatOpen;
            }
            else if (released == KEY_RIDE && !pS3GH5Kit.Checked)
            {
                index = Drumkit.Ride;
            }
            else if (released == KEY_CRASH)
            {
                index = Drumkit.Crash;
            }
            else if (released == KEY_KICK_PEDAL)
            {
                index = Drumkit.KickPedal;
            }
            else if (released == KEY_HIHAT_PEDAL && !pS3GH5Kit.Checked)
            {
                index = Drumkit.HiHatPedal;
            }
            if (index == -1) return;
            STATE_INPUT[index] = false;
            UpdateDrumHits(index);
        }

        private void frmMain_MouseClick(object sender, MouseEventArgs e)
        {
            ActiveControl = null;
            picTrack.Focus();
        }

        private void exitToolStripMenuItem_Click(object sender, EventArgs e)
        {
            Dispose();
        }

        private void minimizeToTray_Click(object sender, EventArgs e)
        {
            NotifyTray_MouseDoubleClick(sender, null);
        }

        private sealed class DarkRenderer : ToolStripProfessionalRenderer
        {
            public DarkRenderer() : base(new DarkColors())
            {
            }
        }

        private sealed class DarkColors : ProfessionalColorTable
        {
            public override Color MenuItemSelected
            {
                get { return mMenuHighlight; }
            }

            public override Color MenuItemSelectedGradientBegin
            {
                get { return mMenuHighlight; }
            }

            public override Color MenuItemSelectedGradientEnd
            {
                get { return mMenuHighlight; }
            }

            public override Color MenuBorder
            {
                get { return mMenuBorder; }
            }

            public override Color MenuItemBorder
            {
                get { return mMenuBorder; }
            }

            public override Color MenuItemPressedGradientBegin
            {
                get { return mMenuHighlight; }
            }

            public override Color MenuItemPressedGradientEnd
            {
                get { return mMenuHighlight; }
            }

            public override Color MenuItemPressedGradientMiddle
            {
                get { return mMenuHighlight; }
            }

            public override Color CheckBackground
            {
                get { return mMenuHighlight; }
            }

            public override Color CheckPressedBackground
            {
                get { return mMenuHighlight; }
            }

            public override Color CheckSelectedBackground
            {
                get { return mMenuHighlight; }
            }

            public override Color ButtonSelectedBorder
            {
                get { return mMenuHighlight; }
            }

            public override Color SeparatorDark
            {
                get { return mMenuText; }
            }

            public override Color SeparatorLight
            {
                get { return mMenuText; }
            }

            public override Color ImageMarginGradientBegin
            {
                get { return mMenuBackground; }
            }

            public override Color ImageMarginGradientEnd
            {
                get { return mMenuBackground; }
            }

            public override Color ImageMarginGradientMiddle
            {
                get { return mMenuBackground; }
            }

            public override Color ToolStripDropDownBackground
            {
                get { return mMenuBackground; }
            }
        }

        private void UpdateNoteState(int note, bool isTom)
        {
            var index = -1;
            switch (note)
            {
                case 100:
                case 88:
                case 76:
                case 64:
                    index = isTom ? Drumkit.TomGreen : Drumkit.Crash;
                    break;
                case 99:
                case 87:
                case 75:
                case 63:
                    index = isTom ? Drumkit.TomBlue : (pS3GH5Kit.Checked ? Drumkit.Crash : Drumkit.Ride);
                    break;
                case 98:
                case 86:
                case 74:
                case 62:
                    index = isTom ? (pS3GH5Kit.Checked ? Drumkit.TomBlue : Drumkit.TomYellow) : Drumkit.HiHatOpen;
                    break;
                case 97:
                case 85:
                case 73:
                case 61:
                    index = Drumkit.Snare;
                    break;
                case 96:
                case 84:
                case 72:
                case 60:
                    index = Drumkit.KickPedal;
                    break;
            }
            if (index == -1) return;
            DrumKitComponents[index].Image = null;
            UpdateStageKitLights(index, false);
        }

        private void PlayNoteStream(int note, bool isTom)
        {
            var index = -1;
            switch (note)
            {
                case 100:
                case 88:
                case 76:
                case 64:
                    index = isTom ? Drumkit.TomGreen : Drumkit.Crash;
                    break;
                case 99:
                case 87:
                case 75:
                case 63:
                    index = isTom ? Drumkit.TomBlue : (pS3GH5Kit.Checked ? Drumkit.Crash : Drumkit.Ride);
                    break;
                case 98:
                case 86:
                case 74:
                case 62:
                    index = isTom ? (pS3GH5Kit.Checked ? Drumkit.TomBlue : Drumkit.TomYellow) : Drumkit.HiHatOpen;
                    break;
                case 97:
                case 85:
                case 73:
                case 61:
                    index = Drumkit.Snare;
                    break;
                case 96:
                case 84:
                case 72:
                case 60:
                    index = Drumkit.KickPedal;
                    break;
            }
            if (index == -1) return;
            PlaySample(index, 100);
        }

        private Color GetNoteColor(int note_number)
        {
            Color color;
            switch (note_number)
            {
                case 96:
                case 84:
                case 72:
                case 60:
                    color = ChartOrange;
                    break;
                case 97:
                case 85:
                case 73:
                case 61:
                    color = ChartRed;
                    break;
                case 110:
                case 98:
                case 86:
                case 74:
                case 62:
                    color = ChartYellow;
                    break;
                case 111:
                case 99:
                case 87:
                case 75:
                case 63:
                    color = ChartBlue;
                    break;
                case 112:
                case 100:
                case 88:
                case 76:
                case 64:
                    color = ChartGreen;
                    break;
                default:
                    color = Color.FromArgb(byte.MaxValue, byte.MaxValue, byte.MaxValue);
                    break;
            }
            return color;
        }

        private void showMetronome_Click(object sender, EventArgs e)
        {
            panelMetronome.Visible = showMetronome.Checked;
            if (!showMetronome.Checked)
            {
                Metronome.Enabled = false;
            }
        }

        private void MetronomeOn_MouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left || Metronome.Enabled) return;
            Metronome.Enabled = true;
        }

        private void MetronomeOff_MouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left || !Metronome.Enabled) return;
            Metronome.Enabled = false;
        }

        private void MetronomeDown_MouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            MetronomeTempo = ((MetronomeTempo - 10)) / 10 * 10;
            UpdateMetronome();
        }

        private void UpdateMetronome()
        {
            if (MetronomeTempo < 10)
            {
                MetronomeTempo = 10;
            }
            else if (MetronomeTempo > 500)
            {
                MetronomeTempo = 500;
            }
            Metronome.Interval = 60000 / MetronomeTempo;
            lblTempo.Invoke(
                new MethodInvoker(() => lblTempo.Text = MetronomeTempo.ToString(CultureInfo.InvariantCulture)));
        }

        private void MetronomeUp_MouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            MetronomeTempo = ((MetronomeTempo + 10)) / 10 * 10;
            UpdateMetronome();
        }

        private void Metronome_Tick(object sender, EventArgs e)
        {
            if (STREAM_METRONOME == 0) return;
            if (MetronomeCount == 4)
            {
                MetronomeCount = 1;
            }
            else
            {
                MetronomeCount++;
            }
            if (MetronomeCount == 1 && STREAM_METRONOME_BEAT != 0)
            {
                Bass.BASS_ChannelPlay(STREAM_METRONOME_BEAT, true);
            }
            else
            {
                Bass.BASS_ChannelPlay(STREAM_METRONOME, true);
            }
        }

        private void viewChangeLog_Click(object sender, EventArgs e)
        {
            const string changelog = "rokdrummer_changelog.txt";
            if (!File.Exists(Application.StartupPath + "\\" + changelog))
            {
                MessageBox.Show("Changelog file is missing!", AppName, MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            Process.Start(Application.StartupPath + "\\" + changelog);
        }

        private void UpdateDrumKitSelection(ToolStripMenuItem item)
        {
            rockBand1.Checked = false;
            rockBand2.Checked = false;
            rockBand4.Checked = false;
            pS3EKit.Checked = false;
            pS3GH5Kit.Checked = false;
            pS4RB4.Checked = false;
            pcStageTour.Checked = false;
            item.Checked = true;
            UpdateDrumKit();
            if (initializationComplete) EnsureDrumInputSource();
            if (item != pS3EKit && item != pS3GH5Kit) return;
            SaveConfig();
            Application.Restart();
        }

        private void rockBand1_Click(object sender, EventArgs e)
        {
            UpdateDrumKitSelection((ToolStripMenuItem)sender);
        }

        private void cboCharts_MouseLeave(object sender, EventArgs e)
        {
            picTrack.Focus();
        }

        private void picTrack_MouseClick(object sender, MouseEventArgs e)
        {
            picTrack.Focus();
        }

        private void cboCharts_SelectedIndexChanged(object sender, EventArgs e)
        {
            int index = cboCharts.SelectedIndex;
            ActiveChart = index >= 0 && index < availableDrumCharts.Count ? availableDrumCharts[index] : null;
            ResetPlayedNotes();
            picTrack.Invalidate();
        }

        private void ResetPlayedNotes()
        {
            if (ActiveChart == null) return;
            foreach (var note in ActiveChart.ChartedNotes)
            {
                note.Played = false;
                note.Stopped = false;
            }
        }

        private void showChartSelection_Click(object sender, EventArgs e)
        {
            panelCharts.Visible = showChartSelection.Checked && playAlongMode.Checked;
        }

        private void autoPlayWithChart_Click(object sender, EventArgs e)
        {
            ResetControllerInput();
            for (var i = 0; i < DRUM_PARTS; i++)
            {
                DrumKitComponents[i].Image = null;
                STATE_INPUT[i] = false;
            }
        }

        private void customizeLayout_Click(object sender, EventArgs e)
        {
            if (!customizeLayout.Checked && !SaveLayout())
            {
                customizeLayout.Checked = true;
                return;
            }
            ConnectionTimer.Enabled = !customizeLayout.Checked;
            StopEverything();
            if (customizeLayout.Checked)
            {
                ResetControllerInput();
                DrumsTimer.Enabled = false;
            }
            panelMetronome.Visible = showMetronome.Checked || customizeLayout.Checked;
            for (var i = 0; i < DRUM_PARTS; i++)
            {
                DrumKitComponents[i].Image = customizeLayout.Checked ? DrumKitResources[i] : null;
                toolTip1.SetToolTip(DrumKitComponents[i],
                    customizeLayout.Checked ? "Click to reposition" : "Click to play");
            }
            toolTip1.SetToolTip(panelMetronome, customizeLayout.Checked ? "Click to reposition" : "");
        }

        private void picHiHat_MouseMove(object sender, MouseEventArgs e)
        {
            var box = (PictureBox)sender;
            if (!customizeLayout.Checked || box.Cursor != Cursors.NoMove2D) return;
            MoveLayoutControl(box);
        }

        private void panelMetronome_MouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left || !customizeLayout.Checked) return;
            var panel = (Panel)sender;
            panel.Cursor = Cursors.NoMove2D;
        }

        private void panelMetronome_MouseUp(object sender, MouseEventArgs e)
        {
            var panel = (Panel)sender;
            panel.Cursor = Cursors.Default;
        }

        private void panelMetronome_MouseMove(object sender, MouseEventArgs e)
        {
            var panel = (Panel)sender;
            if (!customizeLayout.Checked || panel.Cursor != Cursors.NoMove2D) return;
            MoveLayoutControl(panel);
        }

        private void MoveLayoutControl(Control control)
        {
            Point mouse = control.Parent.PointToClient(MousePosition);
            var position = new Point(mouse.X - control.Width / 2, mouse.Y - control.Height / 2);
            if (position == control.Location) return;
            control.Location = position;
            layoutDirty = true;
        }

        private void resetLayout_Click(object sender, EventArgs e)
        {
            try
            {
                if (File.Exists(CurrentLayoutSettingsFile)) File.Delete(CurrentLayoutSettingsFile);
                LoadLayout();
            }
            catch (Exception ex)
            {
                MessageBox.Show("Could not reset layout:\n" + ex.Message,
                    AppName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void doubleBassPedal_Click(object sender, EventArgs e)
        {
            if (!audioInitialized || closing || string.IsNullOrEmpty(ActiveDrumKit)) return;
            var sound = Path.Combine(ActiveDrumKit, (doubleBassPedal.Checked ? "kick" : "hihat_kick") + ".wav");
            var error = drumSamples.ReplacePad(Drumkit.HiHatPedal, sound);
            if (error != null)
                MessageBox.Show(error, AppName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        private void ChangeLayout(string layout)
        {
            string nextLayout = Path.Combine(LayoutPath, layout) + Path.DirectorySeparatorChar;
            if (string.Equals(layout, CurrentLayoutName, StringComparison.OrdinalIgnoreCase))
            {
                UpdateLayoutMenuSelection();
                return;
            }
            if (!File.Exists(Path.Combine(nextLayout, "layout.config")) || !SaveLayout())
            {
                UpdateLayoutMenuSelection();
                return;
            }
            var oldLayout = CurrentLayout;
            CurrentLayout = nextLayout;
            if (!LoadLayoutImages())
            {
                CurrentLayout = oldLayout;
                UpdateLayoutMenuSelection();
                return;
            }
            LoadLayout();
            UpdateLayoutMenuSelection();
        }

        private void layoutIon_Click(object sender, EventArgs e)
        {
            CheckUncheckLayouts(sender);
            ChangeLayout("ion");
        }

        private void layoutRB1_Click(object sender, EventArgs e)
        {
            CheckUncheckLayouts(sender);
            ChangeLayout("rb1");
        }

        private void layoutRB2_Click(object sender, EventArgs e)
        {
            CheckUncheckLayouts(sender);
            ChangeLayout("rb2");
        }

        private void layoutCustom_Click(object sender, EventArgs e)
        {
            CheckUncheckLayouts(sender);
            ChangeLayout("custom");
        }

        private void layoutTron_Click(object sender, EventArgs e)
        {
            CheckUncheckLayouts(sender);
            ChangeLayout("tron");
        }

        private void CheckUncheckLayouts(object sender)
        {
            layoutIon.Checked = false;
            layoutRB1.Checked = false;
            layoutRB2.Checked = false;
            layoutCustom.Checked = false;
            layoutTron.Checked = false;
            layoutGH5.Checked = false;
            layoutStageTour.Checked = false;
            ((ToolStripMenuItem)sender).Checked = true;
        }

        private void layoutGH5_Click(object sender, EventArgs e)
        {
            CheckUncheckLayouts(sender);
            ChangeLayout("gh5");
        }

        private void debugDrumInput_Click(object sender, EventArgs e)
        {
            lblDebug.Visible = debugDrumInput.Checked && DrumsTimer.Enabled;
            lastControllerDiagnostic = null;
            lblDebug.Text = "DEBUG = ";
        }

        private void lblDebug_MouseClick(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            Clipboard.SetText(lblDebug.Text);
            MessageBox.Show("Debugging info copied to clipboard", AppName, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private void UncheckAllStageKits()
        {
            stageKitPlayer1.Checked = false;
            stageKitPlayer2.Checked = false;
            stageKitPlayer3.Checked = false;
            stageKitPlayer4.Checked = false;
            stageKitDisabled.Checked = false;
        }

        private void stageKitPlayer1_Click(object sender, EventArgs e)
        {
            UncheckAllStageKits();
            stageKitPlayer1.Checked = true;
            if (player1.Checked)
            {
                player2_Click(sender, e);
            }
            StopStageKit();
            stageKitIndex = 0;
        }

        private void stageKitPlayer2_Click(object sender, EventArgs e)
        {
            UncheckAllStageKits();
            stageKitPlayer2.Checked = true;
            if (player2.Checked)
            {
                player1_Click(sender, e);
            }
            StopStageKit();
            stageKitIndex = 1;
        }

        private void stageKitPlayer3_Click(object sender, EventArgs e)
        {
            UncheckAllStageKits();
            stageKitPlayer3.Checked = true;
            if (player3.Checked)
            {
                player1_Click(sender, e);
            }
            StopStageKit();
            stageKitIndex = 2;
        }

        private void stageKitPlayer4_Click(object sender, EventArgs e)
        {
            UncheckAllStageKits();
            stageKitPlayer4.Checked = true;
            if (player4.Checked)
            {
                player1_Click(sender, e);
            }
            StopStageKit();
            stageKitIndex = 3;
        }

        private void stageKitDisabled_Click(object sender, EventArgs e)
        {
            UncheckAllStageKits();
            stageKitDisabled.Checked = true;
            StopStageKit();
        }

        private void layoutStageTour_Click(object sender, EventArgs e)
        {
            CheckUncheckLayouts(sender);
            ChangeLayout("stagetour");
        }
    }

    public class DrumKit
    {
        public int Snare = (int)DrumPad.Snare;
        public int Flam = (int)DrumPad.Flam;
        public int TomYellow = (int)DrumPad.TomYellow;
        public int TomBlue = (int)DrumPad.TomBlue;
        public int TomGreen = (int)DrumPad.TomGreen;
        public int HiHatOpen = (int)DrumPad.HiHatOpen;
        public int HiHatClosed = (int)DrumPad.HiHatClosed;
        public int Ride = (int)DrumPad.Ride;
        public int Crash = (int)DrumPad.Crash;
        public int KickPedal = (int)DrumPad.KickPedal;
        public int HiHatPedal = (int)DrumPad.HiHatPedal;
    }
}











