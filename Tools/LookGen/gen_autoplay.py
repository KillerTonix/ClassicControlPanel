# Generates Views/Look/AutoPlayPage.xaml (rows are regular; written by script to keep them consistent).
groups = [
    [("Audio CD", "ap.media.cdaudio", "-85"), ("Enhanced audio CD", "ap.media.cdenhanced", "-137")],
    [("DVD movie", "ap.media.dvd", "-136"), ("Enhanced DVD movie", "ap.media.dvdenhanced", "-138")],
    [("Software and games", "ap.media.software", "-87")],
    [("Pictures", "ap.media.pictures", "-132"), ("Video files", "ap.media.video", "-133"), ("Audio files", "ap.media.audio", "-131")],
    [("Blank CD", "ap.media.blankcd", "-61"), ("Blank DVD", "ap.media.blankdvd", "-61"), ("Blank BD", "ap.media.blankbd", "-61"),
     ("Mixed content", "ap.media.mixed", "-134")],
    [("Blu-ray disc movie", "ap.media.bluray", "-140"), ("DVD-Audio", "ap.media.dvdaudio", "-135"), ("Video CD", "ap.media.vcd", "-141"),
     ("Super Video CD", "ap.media.svcd", "-142")],
]
rows = []
for gi, g in enumerate(groups):
    for ri, (label, sid, icon) in enumerate(g):
        top = 19 if (ri == 0 and gi > 0) else 0
        rows.append(f'''                <Grid Style="{{StaticResource Row}}" Margin="0,{top},0,0">
                    <Image l:LookIcon.Source="res:imageres.dll,{icon}" l:LookIcon.Size="16" HorizontalAlignment="Left" VerticalAlignment="Center" />
                    <TextBlock Text="{label}" Margin="21,0,0,0" VerticalAlignment="Center" HorizontalAlignment="Left" />
                    <ComboBox Style="{{StaticResource Choice}}" AutomationProperties.Name="{label}"
                              ItemsSource="{{Binding Settings[{sid}].Options}}" DisplayMemberPath="Label"
                              SelectedItem="{{Binding Settings[{sid}].SelectedOption}}" />
                </Grid>''')
xaml = f'''<UserControl x:Class="ClassicControlPanel.Views.Look.AutoPlayPage"
             xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
             xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
             xmlns:l="clr-namespace:ClassicControlPanel.Views.Look">
    <!-- AutoPlay (reference: Tools/VmTest/out/ref/AutoPlay.png). No task pane; rows 30px apart, 19px more between groups;
         the check box and every dropdown are the catalog's ap.* settings, saved with Save. -->
    <UserControl.Resources>
        <Style x:Key="Row" TargetType="Grid">
            <Setter Property="Height" Value="30" />
        </Style>
        <Style x:Key="Choice" TargetType="ComboBox" BasedOn="{{StaticResource {{x:Type ComboBox}}}}">
            <Setter Property="Width" Value="350" />
            <Setter Property="Height" Value="24" />
            <Setter Property="Margin" Value="221,0,0,0" />
            <Setter Property="HorizontalAlignment" Value="Left" />
            <Setter Property="VerticalAlignment" Value="Center" />
        </Style>
        <!-- "Media" / "Devices" with a line to the right edge. -->
        <Style x:Key="Header" TargetType="HeaderedContentControl">
            <Setter Property="Focusable" Value="False" />
            <Setter Property="Template">
                <Setter.Value>
                    <ControlTemplate TargetType="HeaderedContentControl">
                        <DockPanel>
                            <ContentPresenter ContentSource="Header" DockPanel.Dock="Left" />
                            <Rectangle Height="1" Fill="#D5DFE5" Margin="4,1,0,0" VerticalAlignment="Center" />
                        </DockPanel>
                    </ControlTemplate>
                </Setter.Value>
            </Setter>
        </Style>
    </UserControl.Resources>

    <l:Win7Page ShowPane="False">
        <l:Win7Page.Footer>
            <Border Style="{{StaticResource L.CommandBar}}">
                <StackPanel Orientation="Horizontal" HorizontalAlignment="Right">
                    <Button Style="{{StaticResource L.BarButton}}" Content="_Save" IsDefault="True" Command="{{Binding OkCommand}}"
                            AutomationProperties.Name="Save" />
                    <Button Style="{{StaticResource L.BarButton}}" Content="_Cancel" IsCancel="True" Command="{{Binding CancelCommand}}"
                            AutomationProperties.Name="Cancel" />
                </StackPanel>
            </Border>
        </l:Win7Page.Footer>

        <StackPanel Margin="37,0,-10,0">
            <TextBlock Style="{{StaticResource L.Title}}" Margin="0,12,0,0" Text="Choose what happens when you insert each type of media or device" />
            <CheckBox Content="Use AutoPlay for all media and devices" Margin="0,5,0,0" HorizontalAlignment="Left"
                      IsChecked="{{Binding Settings[ap.enabled].IsChecked}}" />
            <HeaderedContentControl Style="{{StaticResource Header}}" Header="Media" Margin="0,11,0,10" />
{chr(10).join(rows)}
            <HeaderedContentControl Style="{{StaticResource Header}}" Header="Devices" Margin="0,19,0,0" />
            <TextBlock Text="Devices that you connect to your computer will be listed here." HorizontalAlignment="Center" Margin="0,20,0,0" />
            <Button Style="{{StaticResource L.Button}}" Content="_Reset all defaults" Margin="1,13,0,0"
                    Command="{{Binding Settings[ap.reset].ActionCommand}}" AutomationProperties.Name="Reset all defaults" />
        </StackPanel>
    </l:Win7Page>
</UserControl>
'''
open(r'C:\Users\Artur\source\repos\ClassicControlPanel\Views\Look\AutoPlayPage.xaml', 'w', encoding='utf-8', newline='\r\n').write(xaml)
print('ok')
