// OpenROM — Universal ROM Compression Suite
// C# port of the Flutter GUI by M5 Dev | GPL v3

using System.Windows.Controls;
using OpenRom.Core;

namespace OpenRom.Gui.Views;

public partial class AboutView : UserControl
{
    public AboutView()
    {
        InitializeComponent();
        VersionText.Text = VersionReader.ReadAppVersion();
    }
}
