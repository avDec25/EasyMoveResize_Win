namespace EasyMoveResize;

internal sealed class HotkeyDialog : Form
{
    private readonly ComboBox firstKey = new() { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
    private readonly ComboBox secondKey = new() { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
    private readonly Label preview = new() { AutoSize = true };
    private readonly Button save = new() { Text = "Save", AutoSize = true, DialogResult = DialogResult.OK };

    public HotkeyDialog(GestureHotkey hotkey, Icon icon)
    {
        Text = "Gesture shortcut";
        Icon = icon;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterScreen;
        ShowInTaskbar = false;
        MinimizeBox = false;
        MaximizeBox = false;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;

        var choices = GestureHotkey.Choices.Select(key => new KeyChoice(key, GestureHotkey.Name(key))).ToArray();
        firstKey.Items.AddRange(choices);
        secondKey.Items.Add(new KeyChoice(Keys.None, "None"));
        secondKey.Items.AddRange(choices);
        firstKey.SelectedIndex = Array.FindIndex(choices, choice => choice.Key == hotkey.First);
        secondKey.SelectedIndex = Array.FindIndex(choices, choice => choice.Key == hotkey.Second) + 1;
        firstKey.AccessibleName = "First key";
        secondKey.AccessibleName = "Second key (optional)";

        var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
        var buttons = new FlowLayoutPanel
        {
            AutoSize = true,
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false
        };
        buttons.Controls.AddRange([cancel, save]);
        AcceptButton = save;
        CancelButton = cancel;

        var layout = new TableLayoutPanel
        {
            AutoSize = true,
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            Padding = new Padding(12)
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        layout.Controls.Add(new Label { Text = "First key", AutoSize = true }, 0, 0);
        layout.Controls.Add(new Label { Text = "Second key (optional)", AutoSize = true }, 1, 0);
        layout.Controls.Add(firstKey, 0, 1);
        layout.Controls.Add(secondKey, 1, 1);
        layout.Controls.Add(preview, 0, 2);
        layout.SetColumnSpan(preview, 2);
        layout.Controls.Add(buttons, 0, 3);
        layout.SetColumnSpan(buttons, 2);
        layout.MinimumSize = new Size(330, 0);
        Controls.Add(layout);

        firstKey.SelectedIndexChanged += (_, _) => UpdatePreview();
        secondKey.SelectedIndexChanged += (_, _) => UpdatePreview();
        UpdatePreview();
    }

    public GestureHotkey Selection => new(((KeyChoice)firstKey.SelectedItem!).Key,
        ((KeyChoice)secondKey.SelectedItem!).Key);

    private void UpdatePreview()
    {
        var shortcut = Selection;
        save.Enabled = shortcut.IsValid;
        preview.Text = shortcut.IsValid
            ? $"Move with {shortcut.MoveLabel} + mouse.\nResize with {shortcut.ResizeLabel} + mouse."
            : "Choose two different keys, or set the second key to None.";
    }

    private sealed record KeyChoice(Keys Key, string Label)
    {
        public override string ToString() => Label;
    }
}
