using AssetSalad.App.Controls;

namespace AssetSalad.App;

internal sealed class AboutDialog : Form
{
    public AboutDialog()
    {
        Text = "About AssetSalad";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(420, 250);
        Icon = IconHelper.LoadAppIcon();

        var picture = new PictureBox
        {
            Image = IconHelper.LoadAppLogoImage(),
            SizeMode = PictureBoxSizeMode.Zoom,
            Location = new Point(20, 24),
            Size = new Size(96, 96)
        };

        var titleLabel = new Label
        {
            Text = "AssetSalad",
            Font = new Font("Segoe UI", 16F, FontStyle.Bold),
            Location = new Point(132, 24),
            AutoSize = true
        };

        var subtitleLabel = new Label
        {
            Text = "Unity .assets & .unity3d Viewer & Editor\n" +
                   "Version 1.0  •  GNU GPLv3\n\n" +
                   "Supports .assets, .unity3d bundles, level* scenes, and globalgamemanagers: Textures, Sprites, Audio (FSB5), 3D Meshes, Particles, Video, Fonts, Materials, Animations, and MonoBehaviours.",
            Font = new Font("Segoe UI", 9.5F),
            Location = new Point(134, 62),
            Size = new Size(265, 120)
        };

        var okButton = new Button
        {
            Text = "OK",
            DialogResult = DialogResult.OK,
            Location = new Point(315, 204),
            Size = new Size(85, 28)
        };

        Controls.AddRange(new Control[] { picture, titleLabel, subtitleLabel, okButton });
        AcceptButton = okButton;
    }
}
