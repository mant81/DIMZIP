using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace Dimzip.Desktop.Views;

public partial class ExtractionOptionsWindow : Window
{
    public string Destination { get; private set; } = string.Empty;
    public bool SelectedOnly => SelectedScope.IsChecked==true;

    public ExtractionOptionsWindow(string archivePath,int selectedCount,bool selectedOnly=false)
    {
        InitializeComponent();
        ArchiveName.Text=Path.GetFileName(archivePath);
        ArchiveName.ToolTip=archivePath;
        SelectedScope.Content=$"선택한 {selectedCount}개 항목";
        SelectedScope.IsEnabled=selectedCount>0;
        SelectedScope.IsChecked=selectedOnly && selectedCount>0;
        AllScope.IsChecked=!SelectedScope.IsChecked;
        var name=Path.GetFileName(archivePath);
        var stem=name.EndsWith(".tar.gz",StringComparison.OrdinalIgnoreCase) ? name[..^7] : Path.GetFileNameWithoutExtension(name);
        if(string.IsNullOrWhiteSpace(stem)) stem=name+" 풀기";
        DestinationInput.Text=Path.Combine(Path.GetDirectoryName(archivePath)!,stem);
    }
    private void Destination_Changed(object sender,TextChangedEventArgs e)
    {
        if(ExtractConfirmButton==null || ValidationMessage==null) return;
        var input=DestinationInput.Text.Trim();
        try
        {
            if(string.IsNullOrWhiteSpace(input) || !FrameworkCompat.IsPathFullyQualified(input)) throw new ArgumentException();
            var destination=Path.GetFullPath(input);
            if(string.Equals(destination.TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar),
                Path.GetPathRoot(destination)?.TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar),StringComparison.OrdinalIgnoreCase))
            {
                Destination=string.Empty;
                ExtractConfirmButton.IsEnabled=false;
                ValidationMessage.Text="드라이브 안에 새 폴더 경로를 입력하세요.";
                return;
            }
            Destination=destination;
            ExtractConfirmButton.IsEnabled=true;
            ValidationMessage.Text=string.Empty;
        }
        catch(Exception error) when(error is ArgumentException or NotSupportedException or IOException or System.Security.SecurityException)
        {
            Destination=string.Empty;
            ExtractConfirmButton.IsEnabled=false;
            ValidationMessage.Text="저장할 폴더의 전체 경로를 입력하세요.";
        }
    }
    private void Browse_Click(object sender,RoutedEventArgs e)
    {
        var picker=new OpenFolderDialog { Title="압축을 풀 폴더 선택" };
        if(Directory.Exists(DestinationInput.Text)) picker.InitialDirectory=DestinationInput.Text;
        if(picker.ShowDialog(this)==true) DestinationInput.Text=picker.FolderName;
    }
    private void Confirm_Click(object sender,RoutedEventArgs e)
    {
        Destination_Changed(DestinationInput,new TextChangedEventArgs(TextBox.TextChangedEvent,UndoAction.None));
        if(ExtractConfirmButton.IsEnabled) DialogResult=true;
    }
}
