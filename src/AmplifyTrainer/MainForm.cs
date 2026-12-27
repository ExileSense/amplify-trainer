namespace AmplifyTrainer;

public class MainForm : Form
{
    private readonly Config config = Config.Load();
    private readonly BeatmapLibrary library = new();

    private readonly TextBox folderBox = new();
    private readonly TextBox searchBox = new();
    private readonly ListBox results = new();
    private readonly Label resultCount = new();

    private readonly TrackBar multiplier = new();
    private readonly Label multiplierLabel = new();
    private readonly CheckBox spaceStreams = new();
    private readonly CheckBox rotateSliders = new();
    private readonly CheckBox accentAngles = new();
    private readonly CheckBox kiaiOnly = new();

    private readonly Button generate = new();
    private readonly Label status = new();

    private CancellationTokenSource? scanCts;
    private List<BeatmapEntry> shown = new();

    private const int max_shown = 300;

    public MainForm()
    {
        Text = "Amplify Trainer";
        ClientSize = new Size(520, 560);
        MinimumSize = new Size(460, 520);
        StartPosition = FormStartPosition.CenterScreen;
        Font = SystemFonts.MessageBoxFont ?? Font;

        int y = 12;

        Controls.Add(new Label { Text = "osu!stable Songs folder", Left = 12, Top = y, Width = 200, AutoSize = true });
        y += 20;

        folderBox.SetBounds(12, y, 400, 23);
        folderBox.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        folderBox.Text = config.SongsFolder.Length > 0 ? config.SongsFolder : Config.GuessSongsFolder();
        Controls.Add(folderBox);

        var browse = new Button { Text = "Browse…", Left = 418, Top = y - 1, Width = 86, Height = 25, Anchor = AnchorStyles.Top | AnchorStyles.Right };
        browse.Click += (_, _) => chooseFolder();
        Controls.Add(browse);
        y += 34;

        var rescan = new Button { Text = "Rescan", Left = 12, Top = y, Width = 86, Height = 25 };
        rescan.Click += (_, _) => startScan();
        Controls.Add(rescan);

        var cleanup = new Button { Text = "Delete generated maps", Left = 104, Top = y, Width = 160, Height = 25 };
        cleanup.Click += (_, _) => deleteGenerated();
        Controls.Add(cleanup);
        y += 36;

        Controls.Add(new Label { Text = "Search", Left = 12, Top = y + 4, Width = 50, AutoSize = true });
        searchBox.SetBounds(62, y, 442, 23);
        searchBox.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        searchBox.TextChanged += (_, _) => refreshResults();
        Controls.Add(searchBox);
        y += 30;

        results.SetBounds(12, y, 492, 180);
        results.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom;
        results.IntegralHeight = false;
        results.DoubleClick += (_, _) => runGenerate();
        results.SelectedIndexChanged += (_, _) => updateGenerateState();
        Controls.Add(results);
        y += 186;

        resultCount.SetBounds(12, y, 492, 16);
        resultCount.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom;
        resultCount.ForeColor = SystemColors.GrayText;
        resultCount.UseMnemonic = false;
        Controls.Add(resultCount);
        y += 22;

        multiplierLabel.SetBounds(12, y, 200, 18);
        multiplierLabel.Anchor = AnchorStyles.Left | AnchorStyles.Bottom;
        Controls.Add(multiplierLabel);
        y += 20;

        // The mod's own range: 0.5 to 3.0 in steps of 0.05.
        multiplier.SetBounds(8, y, 496, 40);
        multiplier.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom;
        multiplier.Minimum = 10;
        multiplier.Maximum = 60;
        multiplier.TickFrequency = 5;
        multiplier.SmallChange = 1;
        multiplier.LargeChange = 5;
        multiplier.Value = Math.Clamp((int)Math.Round(config.SpacingMultiplier * 20), 10, 60);
        multiplier.ValueChanged += (_, _) => updateMultiplierLabel();
        Controls.Add(multiplier);
        y += 44;

        addCheck(spaceStreams, "Space streams", config.SpaceStreams, 12, ref y, false);
        addCheck(rotateSliders, "Rotate sliders to fit", config.RotateSliders, 12, ref y, true);
        int rightColumn = y;
        y -= 52;
        addCheck(accentAngles, "Accent jump angles", config.AccentAngles, 260, ref y, false);
        addCheck(kiaiOnly, "Kiai only", config.KiaiOnly, 260, ref y, true);
        y = rightColumn + 6;

        generate.SetBounds(12, y, 140, 30);
        generate.Anchor = AnchorStyles.Left | AnchorStyles.Bottom;
        generate.Text = "Generate";
        generate.Click += (_, _) => runGenerate();
        Controls.Add(generate);

        status.SetBounds(160, y + 7, 344, 18);
        status.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom;
        status.ForeColor = SystemColors.GrayText;
        // Without this an "&" in a map's title is eaten as a mnemonic accelerator.
        status.UseMnemonic = false;
        Controls.Add(status);

        AcceptButton = generate;

        updateMultiplierLabel();
        updateGenerateState();

        Shown += (_, _) =>
        {
            if (Directory.Exists(folderBox.Text))
                startScan();
            else
                setStatus("Choose your osu!stable Songs folder to begin.");
        };

        FormClosing += (_, _) => saveConfig();
    }

    private void addCheck(CheckBox box, string text, bool value, int left, ref int y, bool advance)
    {
        box.SetBounds(left, y, 230, 22);
        box.Anchor = AnchorStyles.Left | AnchorStyles.Bottom;
        box.Text = text;
        box.Checked = value;
        Controls.Add(box);
        y += advance ? 30 : 26;
    }

    private double currentMultiplier => multiplier.Value / 20.0;

    private void updateMultiplierLabel() => multiplierLabel.Text = $"Spacing multiplier: {currentMultiplier:0.00}x";

    private void chooseFolder()
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = "Select your osu!stable Songs folder",
            UseDescriptionForTitle = true,
            ShowNewFolderButton = false,
        };

        if (Directory.Exists(folderBox.Text))
            dialog.SelectedPath = folderBox.Text;

        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;

        folderBox.Text = dialog.SelectedPath;
        startScan();
    }

    private void startScan()
    {
        string folder = folderBox.Text.Trim();

        if (!Directory.Exists(folder))
        {
            setStatus("That folder does not exist.");
            return;
        }

        scanCts?.Cancel();
        var cts = scanCts = new CancellationTokenSource();

        setStatus("Scanning…");
        var progress = new Progress<string>(setStatus);

        Task.Run(() =>
        {
            try { library.Scan(folder, progress, cts.Token); }
            catch (OperationCanceledException) { return; }
            catch (Exception e) { BeginInvoke(() => setStatus($"Scan failed: {e.Message}")); return; }

            BeginInvoke(refreshResults);
        }, cts.Token);
    }

    private void refreshResults()
    {
        shown = library.Search(searchBox.Text, max_shown).ToList();

        results.BeginUpdate();
        results.Items.Clear();

        foreach (var entry in shown)
            results.Items.Add(entry.Display);

        results.EndUpdate();

        int total = library.CountMatches(searchBox.Text);
        resultCount.Text = total > shown.Count
            ? $"Showing {shown.Count} of {total:N0} — narrow the search to see more"
            : $"{total:N0} difficult{(total == 1 ? "y" : "ies")}";

        updateGenerateState();
    }

    private void updateGenerateState() => generate.Enabled = results.SelectedIndex >= 0 && results.SelectedIndex < shown.Count;

    private AmplifyOptions currentOptions => new()
    {
        SpacingMultiplier = currentMultiplier,
        SpaceStreams = spaceStreams.Checked,
        RotateSliders = rotateSliders.Checked,
        AccentAngles = accentAngles.Checked,
        KiaiOnly = kiaiOnly.Checked,
    };

    private void runGenerate()
    {
        int index = results.SelectedIndex;

        if (index < 0 || index >= shown.Count)
            return;

        var entry = shown[index];
        generate.Enabled = false;
        setStatus("Generating…");

        var options = currentOptions;

        Task.Run(() =>
        {
            try
            {
                string written = AmplifyConverter.Generate(entry.Path, options);
                BeginInvoke(() =>
                {
                    setStatus($"Wrote {Path.GetFileName(written)}");
                    updateGenerateState();
                });
            }
            catch (Exception e)
            {
                BeginInvoke(() =>
                {
                    setStatus("Failed.");
                    updateGenerateState();
                    MessageBox.Show(this, e.Message, "Could not generate", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                });
            }
        });
    }

    private void deleteGenerated()
    {
        string folder = folderBox.Text.Trim();

        if (!Directory.Exists(folder))
        {
            setStatus("That folder does not exist.");
            return;
        }

        setStatus("Looking for generated maps…");

        Task.Run(() =>
        {
            List<string> hits;

            try { hits = BeatmapLibrary.FindGenerated(folder); }
            catch (Exception e) { BeginInvoke(() => setStatus($"Search failed: {e.Message}")); return; }

            BeginInvoke(() =>
            {
                if (hits.Count == 0)
                {
                    setStatus("No generated maps found.");
                    return;
                }

                var answer = MessageBox.Show(this,
                    $"Delete {hits.Count} difficulty file{(hits.Count == 1 ? "" : "s")} created by this tool?\n\n" +
                    "Only the generated .osu files are removed. Original maps, audio and your scores are untouched.",
                    "Delete generated maps", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);

                if (answer != DialogResult.Yes)
                {
                    setStatus("Nothing deleted.");
                    return;
                }

                int removed = 0, failed = 0;

                foreach (string file in hits)
                {
                    try { File.Delete(file); removed++; }
                    catch { failed++; }
                }

                setStatus(failed == 0
                    ? $"Deleted {removed} file{(removed == 1 ? "" : "s")}. Press F5 in osu! to refresh."
                    : $"Deleted {removed}, could not delete {failed}.");
            });
        });
    }

    private void setStatus(string text)
    {
        if (InvokeRequired)
        {
            BeginInvoke(() => setStatus(text));
            return;
        }

        status.Text = text;
    }

    private void saveConfig()
    {
        config.SongsFolder = folderBox.Text.Trim();
        config.SpacingMultiplier = currentMultiplier;
        config.SpaceStreams = spaceStreams.Checked;
        config.RotateSliders = rotateSliders.Checked;
        config.AccentAngles = accentAngles.Checked;
        config.KiaiOnly = kiaiOnly.Checked;
        config.Save();
    }
}
