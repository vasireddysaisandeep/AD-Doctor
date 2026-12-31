namespace ADDoctor
{
    /// <summary>
    /// Control templates (loaded once at startup with XamlReader). Colours come from Theme via DynamicResource.
    /// Attribute values use single quotes so the XAML can live in a C# verbatim string.
    /// If this fails to parse, the app still runs with default WPF styling (see Theme.StyleError).
    /// </summary>
    public static class Styles
    {
        public const string Xaml = @"
<ResourceDictionary xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
                    xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>

  <!-- outline shown while moving with the keyboard only -->
  <Style x:Key='Focus'>
    <Setter Property='Control.Template'>
      <Setter.Value>
        <ControlTemplate>
          <Rectangle Margin='-1' RadiusX='8' RadiusY='8' StrokeThickness='2' Stroke='{DynamicResource Accent}'/>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
  <Style x:Key='FocusDark'>
    <Setter Property='Control.Template'>
      <Setter.Value>
        <ControlTemplate>
          <Rectangle RadiusX='8' RadiusY='8' StrokeThickness='2' Stroke='{DynamicResource SideStrong}'/>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <!-- ============ Buttons ============ -->
  <Style x:Key='Btn' TargetType='Button'>
    <Setter Property='Background' Value='{DynamicResource Surface}'/>
    <Setter Property='Foreground' Value='{DynamicResource Text}'/>
    <Setter Property='BorderBrush' Value='{DynamicResource Border}'/>
    <Setter Property='BorderThickness' Value='1'/>
    <Setter Property='Padding' Value='12,6'/>
    <Setter Property='Margin' Value='0,0,8,8'/>
    <Setter Property='Cursor' Value='Hand'/>
    <Setter Property='HorizontalContentAlignment' Value='Center'/>
    <Setter Property='FocusVisualStyle' Value='{StaticResource Focus}'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='Button'>
          <Border x:Name='bd' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}'
                  BorderThickness='{TemplateBinding BorderThickness}' CornerRadius='7' Padding='{TemplateBinding Padding}'
                  SnapsToDevicePixels='True'>
            <ContentPresenter HorizontalAlignment='{TemplateBinding HorizontalContentAlignment}' VerticalAlignment='Center'/>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property='IsPressed' Value='True'>
              <Setter TargetName='bd' Property='Opacity' Value='0.8'/>
            </Trigger>
            <Trigger Property='IsEnabled' Value='False'>
              <Setter TargetName='bd' Property='Opacity' Value='0.45'/>
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
    <Style.Triggers>
      <Trigger Property='IsMouseOver' Value='True'>
        <Setter Property='Background' Value='{DynamicResource Hover}'/>
      </Trigger>
    </Style.Triggers>
  </Style>

  <Style x:Key='AccentBtn' TargetType='Button' BasedOn='{StaticResource Btn}'>
    <Setter Property='Background' Value='{DynamicResource Accent}'/>
    <Setter Property='Foreground' Value='{DynamicResource AccentText}'/>
    <Setter Property='BorderBrush' Value='{DynamicResource Accent}'/>
    <Style.Triggers>
      <Trigger Property='IsMouseOver' Value='True'>
        <Setter Property='Background' Value='{DynamicResource AccentHover}'/>
      </Trigger>
    </Style.Triggers>
  </Style>

  <Style x:Key='GhostBtn' TargetType='Button' BasedOn='{StaticResource Btn}'>
    <Setter Property='Background' Value='Transparent'/>
    <Setter Property='BorderThickness' Value='0'/>
  </Style>

  <Style x:Key='IconBtn' TargetType='Button' BasedOn='{StaticResource GhostBtn}'>
    <Setter Property='Padding' Value='8'/>
    <Setter Property='Margin' Value='0,0,2,0'/>
  </Style>

  <Style x:Key='NavBtn' TargetType='Button' BasedOn='{StaticResource GhostBtn}'>
    <Setter Property='HorizontalContentAlignment' Value='Left'/>
    <Setter Property='Padding' Value='10,6'/>
    <Setter Property='Margin' Value='0,1'/>
    <Setter Property='Foreground' Value='{DynamicResource TextDim}'/>
    <Style.Triggers>
      <Trigger Property='IsMouseOver' Value='True'>
        <Setter Property='Foreground' Value='{DynamicResource Text}'/>
      </Trigger>
    </Style.Triggers>
  </Style>

  <!-- buttons on the dark sidebar -->
  <Style x:Key='SideBtn' TargetType='Button' BasedOn='{StaticResource GhostBtn}'>
    <Setter Property='HorizontalContentAlignment' Value='Left'/>
    <Setter Property='Padding' Value='10,6'/>
    <Setter Property='Margin' Value='0,1'/>
    <Setter Property='Foreground' Value='{DynamicResource SideText}'/>
    <Setter Property='FocusVisualStyle' Value='{StaticResource FocusDark}'/>
    <Style.Triggers>
      <Trigger Property='IsMouseOver' Value='True'>
        <Setter Property='Background' Value='{DynamicResource SideHover}'/>
        <Setter Property='Foreground' Value='{DynamicResource SideStrong}'/>
      </Trigger>
    </Style.Triggers>
  </Style>

  <!-- one reading on the dashboard's vital signs strip -->
  <Style x:Key='HeroBtn' TargetType='Button' BasedOn='{StaticResource GhostBtn}'>
    <Setter Property='Foreground' Value='{DynamicResource HeroText}'/>
    <Setter Property='HorizontalContentAlignment' Value='Stretch'/>
    <Setter Property='Padding' Value='14,10'/>
    <Setter Property='Margin' Value='4,0'/>
    <Setter Property='FocusVisualStyle' Value='{StaticResource FocusDark}'/>
    <Style.Triggers>
      <Trigger Property='IsMouseOver' Value='True'>
        <Setter Property='Background' Value='{DynamicResource HeroHover}'/>
      </Trigger>
    </Style.Triggers>
  </Style>

  <!-- tile / card that behaves like a button -->
  <Style x:Key='TileBtn' TargetType='Button'>
    <Setter Property='Background' Value='{DynamicResource Surface}'/>
    <Setter Property='Foreground' Value='{DynamicResource Text}'/>
    <Setter Property='BorderBrush' Value='{DynamicResource Border}'/>
    <Setter Property='BorderThickness' Value='1'/>
    <Setter Property='Padding' Value='16,14'/>
    <Setter Property='Margin' Value='0,0,12,12'/>
    <Setter Property='Cursor' Value='Hand'/>
    <Setter Property='HorizontalContentAlignment' Value='Stretch'/>
    <Setter Property='FocusVisualStyle' Value='{StaticResource Focus}'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='Button'>
          <Border x:Name='bd' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}'
                  BorderThickness='{TemplateBinding BorderThickness}' CornerRadius='10' Padding='{TemplateBinding Padding}'>
            <ContentPresenter HorizontalAlignment='{TemplateBinding HorizontalContentAlignment}'/>
          </Border>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
    <Style.Triggers>
      <Trigger Property='IsMouseOver' Value='True'>
        <Setter Property='BorderBrush' Value='{DynamicResource Accent}'/>
      </Trigger>
    </Style.Triggers>
  </Style>

  <!-- ============ Sidebar navigation ============ -->
  <Style x:Key='Nav' TargetType='RadioButton'>
    <Setter Property='Foreground' Value='{DynamicResource Text}'/>
    <Setter Property='Background' Value='Transparent'/>
    <Setter Property='Padding' Value='12,9'/>
    <Setter Property='Margin' Value='0,1'/>
    <Setter Property='Cursor' Value='Hand'/>
    <Setter Property='FocusVisualStyle' Value='{StaticResource Focus}'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='RadioButton'>
          <Grid>
            <Border x:Name='bd' Background='{TemplateBinding Background}' CornerRadius='8' Padding='{TemplateBinding Padding}'>
              <ContentPresenter VerticalAlignment='Center'/>
            </Border>
            <Border x:Name='bar' Width='3' Height='18' CornerRadius='2' HorizontalAlignment='Left'
                    Background='{DynamicResource Accent}' Visibility='Collapsed'/>
          </Grid>
          <ControlTemplate.Triggers>
            <Trigger Property='IsChecked' Value='True'>
              <Setter TargetName='bar' Property='Visibility' Value='Visible'/>
              <Setter TargetName='bd' Property='Background' Value='{DynamicResource Selected}'/>
              <Setter Property='Foreground' Value='{DynamicResource Accent}'/>
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
    <Style.Triggers>
      <Trigger Property='IsMouseOver' Value='True'>
        <Setter Property='Background' Value='{DynamicResource Hover}'/>
      </Trigger>
    </Style.Triggers>
  </Style>

  <Style x:Key='SideNav' TargetType='RadioButton'>
    <Setter Property='Foreground' Value='{DynamicResource SideText}'/>
    <Setter Property='Background' Value='Transparent'/>
    <Setter Property='Padding' Value='12,9'/>
    <Setter Property='Margin' Value='0,1'/>
    <Setter Property='Cursor' Value='Hand'/>
    <Setter Property='FocusVisualStyle' Value='{StaticResource FocusDark}'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='RadioButton'>
          <Grid>
            <Border x:Name='bd' Background='{TemplateBinding Background}' CornerRadius='8' Padding='{TemplateBinding Padding}'>
              <ContentPresenter VerticalAlignment='Center'/>
            </Border>
            <Border x:Name='bar' Width='3' Height='20' CornerRadius='2' HorizontalAlignment='Left'
                    Background='{DynamicResource SideMark}' Visibility='Collapsed'/>
          </Grid>
          <ControlTemplate.Triggers>
            <Trigger Property='IsMouseOver' Value='True'>
              <Setter TargetName='bd' Property='Background' Value='{DynamicResource SideHover}'/>
              <Setter Property='Foreground' Value='{DynamicResource SideStrong}'/>
            </Trigger>
            <Trigger Property='IsChecked' Value='True'>
              <Setter TargetName='bar' Property='Visibility' Value='Visible'/>
              <Setter TargetName='bd' Property='Background' Value='{DynamicResource SideSel}'/>
              <Setter Property='Foreground' Value='{DynamicResource SideStrong}'/>
              <Setter Property='FontWeight' Value='SemiBold'/>
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <!-- one half of the Active Directory / Microsoft 365 switch at the top of the sidebar -->
  <Style x:Key='SideSwitch' TargetType='RadioButton'>
    <Setter Property='Foreground' Value='{DynamicResource SideText}'/>
    <Setter Property='Background' Value='Transparent'/>
    <Setter Property='FontWeight' Value='SemiBold'/>
    <Setter Property='Cursor' Value='Hand'/>
    <Setter Property='FocusVisualStyle' Value='{StaticResource FocusDark}'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='RadioButton'>
          <Border Background='{TemplateBinding Background}' CornerRadius='7' Padding='4,7'>
            <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/>
          </Border>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
    <Style.Triggers>
      <Trigger Property='IsMouseOver' Value='True'>
        <Setter Property='Foreground' Value='{DynamicResource SideStrong}'/>
      </Trigger>
      <Trigger Property='IsChecked' Value='True'>
        <Setter Property='Background' Value='{DynamicResource SideStrong}'/>
        <Setter Property='Foreground' Value='{DynamicResource SideEdge}'/>
      </Trigger>
    </Style.Triggers>
  </Style>

  <!-- segmented toggle (e.g. 24 h / 7 days) -->
  <Style x:Key='Seg' TargetType='RadioButton'>
    <Setter Property='Background' Value='{DynamicResource Surface2}'/>
    <Setter Property='Foreground' Value='{DynamicResource Text}'/>
    <Setter Property='BorderBrush' Value='{DynamicResource Border}'/>
    <Setter Property='BorderThickness' Value='1'/>
    <Setter Property='Padding' Value='10,5'/>
    <Setter Property='Margin' Value='0,0,4,8'/>
    <Setter Property='Cursor' Value='Hand'/>
    <Setter Property='FocusVisualStyle' Value='{StaticResource Focus}'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='RadioButton'>
          <Border Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}'
                  BorderThickness='{TemplateBinding BorderThickness}' CornerRadius='6' Padding='{TemplateBinding Padding}'>
            <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/>
          </Border>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
    <Style.Triggers>
      <Trigger Property='IsMouseOver' Value='True'>
        <Setter Property='Background' Value='{DynamicResource Hover}'/>
      </Trigger>
      <Trigger Property='IsChecked' Value='True'>
        <Setter Property='Background' Value='{DynamicResource Accent}'/>
        <Setter Property='Foreground' Value='{DynamicResource AccentText}'/>
        <Setter Property='BorderBrush' Value='{DynamicResource Accent}'/>
      </Trigger>
      <!-- a locked choice: the options that can't be picked fade out -->
      <Trigger Property='IsEnabled' Value='False'>
        <Setter Property='Cursor' Value='Arrow'/>
      </Trigger>
      <MultiTrigger>
        <MultiTrigger.Conditions>
          <Condition Property='IsEnabled' Value='False'/>
          <Condition Property='IsChecked' Value='False'/>
        </MultiTrigger.Conditions>
        <Setter Property='Opacity' Value='0.4'/>
        <Setter Property='Foreground' Value='{DynamicResource TextDim}'/>
      </MultiTrigger>
    </Style.Triggers>
  </Style>

  <!-- ============ Text input ============ -->
  <Style x:Key='Search' TargetType='TextBox'>
    <Setter Property='Foreground' Value='{DynamicResource Text}'/>
    <Setter Property='Background' Value='{DynamicResource Surface}'/>
    <Setter Property='BorderBrush' Value='{DynamicResource Border}'/>
    <Setter Property='CaretBrush' Value='{DynamicResource Text}'/>
    <Setter Property='BorderThickness' Value='1'/>
    <!-- Padding is applied once, by the TextBox itself (not repeated on PART_ContentHost) -->
    <Setter Property='Padding' Value='34,8,34,8'/>
    <Setter Property='VerticalContentAlignment' Value='Center'/>
    <Setter Property='FontSize' Value='14'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='TextBox'>
          <Border x:Name='bd' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}'
                  BorderThickness='{TemplateBinding BorderThickness}' CornerRadius='8'>
            <Grid>
              <TextBlock Text='&#xE721;' FontFamily='Segoe Fluent Icons, Segoe MDL2 Assets' FontSize='14'
                         Foreground='{DynamicResource TextDim}' Margin='12,0,0,0' VerticalAlignment='Center' HorizontalAlignment='Left'/>
              <TextBlock x:Name='ph' Text='{TemplateBinding Tag}' Foreground='{DynamicResource TextDim}' Margin='36,0,34,0'
                         VerticalAlignment='Center' Visibility='Collapsed' IsHitTestVisible='False' TextTrimming='CharacterEllipsis'/>
              <ScrollViewer x:Name='PART_ContentHost' VerticalAlignment='Center' Focusable='False'/>
            </Grid>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property='Text' Value=''>
              <Setter TargetName='ph' Property='Visibility' Value='Visible'/>
            </Trigger>
            <Trigger Property='IsKeyboardFocused' Value='True'>
              <Setter TargetName='bd' Property='BorderBrush' Value='{DynamicResource Accent}'/>
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <Style x:Key='Input' TargetType='TextBox'>
    <Setter Property='Foreground' Value='{DynamicResource Text}'/>
    <Setter Property='Background' Value='{DynamicResource Surface}'/>
    <Setter Property='BorderBrush' Value='{DynamicResource Border}'/>
    <Setter Property='CaretBrush' Value='{DynamicResource Text}'/>
    <Setter Property='BorderThickness' Value='1'/>
    <Setter Property='Padding' Value='8,6'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='TextBox'>
          <Border x:Name='bd' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}'
                  BorderThickness='{TemplateBinding BorderThickness}' CornerRadius='6'>
            <Grid>
              <TextBlock x:Name='ph' Text='{TemplateBinding Tag}' Foreground='{DynamicResource TextDim}' Margin='10,0,0,0'
                         VerticalAlignment='Center' Visibility='Collapsed' IsHitTestVisible='False'/>
              <ScrollViewer x:Name='PART_ContentHost' VerticalAlignment='Center' Focusable='False'/>
            </Grid>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property='Text' Value=''>
              <Setter TargetName='ph' Property='Visibility' Value='Visible'/>
            </Trigger>
            <Trigger Property='IsKeyboardFocused' Value='True'>
              <Setter TargetName='bd' Property='BorderBrush' Value='{DynamicResource Accent}'/>
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <Style x:Key='InputPwd' TargetType='PasswordBox'>
    <Setter Property='Foreground' Value='{DynamicResource Text}'/>
    <Setter Property='Background' Value='{DynamicResource Surface}'/>
    <Setter Property='BorderBrush' Value='{DynamicResource Border}'/>
    <Setter Property='CaretBrush' Value='{DynamicResource Text}'/>
    <Setter Property='BorderThickness' Value='1'/>
    <Setter Property='Padding' Value='8,6'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='PasswordBox'>
          <Border x:Name='bd' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}'
                  BorderThickness='{TemplateBinding BorderThickness}' CornerRadius='6'>
            <ScrollViewer x:Name='PART_ContentHost' VerticalAlignment='Center' Focusable='False'/>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property='IsKeyboardFocused' Value='True'>
              <Setter TargetName='bd' Property='BorderBrush' Value='{DynamicResource Accent}'/>
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <!-- ============ Result list items ============ -->
  <Style x:Key='ResultItem' TargetType='ListBoxItem'>
    <Setter Property='Padding' Value='10,7'/>
    <Setter Property='Margin' Value='8,1'/>
    <Setter Property='Foreground' Value='{DynamicResource Text}'/>
    <Setter Property='FocusVisualStyle' Value='{x:Null}'/>
    <Setter Property='HorizontalContentAlignment' Value='Stretch'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='ListBoxItem'>
          <Grid>
            <Border x:Name='bd' Background='Transparent' CornerRadius='6' Padding='{TemplateBinding Padding}'>
              <ContentPresenter HorizontalAlignment='{TemplateBinding HorizontalContentAlignment}'/>
            </Border>
            <Border x:Name='bar' Width='3' Height='18' CornerRadius='2' HorizontalAlignment='Left'
                    Background='{DynamicResource Accent}' Visibility='Collapsed'/>
          </Grid>
          <ControlTemplate.Triggers>
            <Trigger Property='IsMouseOver' Value='True'>
              <Setter TargetName='bd' Property='Background' Value='{DynamicResource Hover}'/>
            </Trigger>
            <Trigger Property='IsSelected' Value='True'>
              <Setter TargetName='bd' Property='Background' Value='{DynamicResource Selected}'/>
              <Setter TargetName='bar' Property='Visibility' Value='Visible'/>
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <!-- ============ Pivot tabs ============ -->
  <Style x:Key='Pivot' TargetType='TabControl'>
    <Setter Property='Background' Value='Transparent'/>
    <Setter Property='BorderThickness' Value='0'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='TabControl'>
          <DockPanel>
            <Border DockPanel.Dock='Top' BorderBrush='{DynamicResource Border}' BorderThickness='0,0,0,1'>
              <WrapPanel IsItemsHost='True'/>
            </Border>
            <ContentPresenter ContentSource='SelectedContent' Margin='0,14,0,0'/>
          </DockPanel>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <Style TargetType='TabItem'>
    <Setter Property='Foreground' Value='{DynamicResource TextDim}'/>
    <Setter Property='Padding' Value='12,9'/>
    <Setter Property='FocusVisualStyle' Value='{x:Null}'/>
    <Setter Property='Cursor' Value='Hand'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='TabItem'>
          <Grid Background='Transparent'>
            <ContentPresenter ContentSource='Header' Margin='{TemplateBinding Padding}' VerticalAlignment='Center'/>
            <Border x:Name='ul' Height='3' CornerRadius='2' VerticalAlignment='Bottom' Margin='12,0'
                    Background='{DynamicResource Accent}' Visibility='Collapsed'/>
          </Grid>
          <ControlTemplate.Triggers>
            <Trigger Property='IsMouseOver' Value='True'>
              <Setter Property='Foreground' Value='{DynamicResource Text}'/>
            </Trigger>
            <Trigger Property='IsSelected' Value='True'>
              <Setter TargetName='ul' Property='Visibility' Value='Visible'/>
              <Setter Property='Foreground' Value='{DynamicResource Text}'/>
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <!-- ============ Data grids ============ -->
  <Style TargetType='DataGrid'>
    <Setter Property='Background' Value='Transparent'/>
    <Setter Property='Foreground' Value='{DynamicResource Text}'/>
    <Setter Property='BorderThickness' Value='0'/>
    <Setter Property='RowBackground' Value='Transparent'/>
    <Setter Property='AlternatingRowBackground' Value='Transparent'/>
    <Setter Property='GridLinesVisibility' Value='Horizontal'/>
    <Setter Property='HorizontalGridLinesBrush' Value='{DynamicResource Border}'/>
    <Setter Property='VerticalGridLinesBrush' Value='Transparent'/>
    <Setter Property='HeadersVisibility' Value='Column'/>
    <Setter Property='RowHeaderWidth' Value='0'/>
    <Setter Property='MinRowHeight' Value='36'/>
  </Style>

  <Style TargetType='DataGridColumnHeader'>
    <Setter Property='Background' Value='{DynamicResource TableHead}'/>
    <Setter Property='Foreground' Value='{DynamicResource Text}'/>
    <Setter Property='FontWeight' Value='SemiBold'/>
    <Setter Property='Padding' Value='10,9'/>
    <Setter Property='BorderBrush' Value='{DynamicResource Border}'/>
    <Setter Property='BorderThickness' Value='0,0,0,1'/>
    <Setter Property='HorizontalContentAlignment' Value='Left'/>
    <Setter Property='Cursor' Value='Hand'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='DataGridColumnHeader'>
          <Grid>
            <Border Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}'
                    BorderThickness='{TemplateBinding BorderThickness}' Padding='{TemplateBinding Padding}'>
              <ContentPresenter HorizontalAlignment='{TemplateBinding HorizontalContentAlignment}' VerticalAlignment='Center'/>
            </Border>
            <Thumb x:Name='PART_RightHeaderGripper' HorizontalAlignment='Right' Width='6' Cursor='SizeWE' Opacity='0'/>
          </Grid>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <Style TargetType='DataGridRow'>
    <Setter Property='Background' Value='{Binding RowBrush}'/>
    <Setter Property='Foreground' Value='{Binding FgBrush}'/>
    <Setter Property='FontWeight' Value='{Binding Weight}'/>
    <Style.Triggers>
      <Trigger Property='IsMouseOver' Value='True'>
        <Setter Property='Background' Value='{DynamicResource Hover}'/>
      </Trigger>
      <Trigger Property='IsSelected' Value='True'>
        <Setter Property='Background' Value='{DynamicResource Selected}'/>
      </Trigger>
    </Style.Triggers>
  </Style>

  <Style TargetType='DataGridCell'>
    <Setter Property='Padding' Value='10,7'/>
    <Setter Property='BorderThickness' Value='0'/>
    <Setter Property='FocusVisualStyle' Value='{x:Null}'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='DataGridCell'>
          <Border Padding='{TemplateBinding Padding}' Background='Transparent'>
            <ContentPresenter VerticalAlignment='Center'/>
          </Border>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
    <Style.Triggers>
      <Trigger Property='IsSelected' Value='True'>
        <Setter Property='Foreground' Value='{DynamicResource Text}'/>
      </Trigger>
    </Style.Triggers>
  </Style>

  <!-- ============ Misc ============ -->
  <Style TargetType='ToolTip'>
    <Setter Property='Background' Value='{DynamicResource Surface}'/>
    <Setter Property='Foreground' Value='{DynamicResource Text}'/>
    <Setter Property='BorderBrush' Value='{DynamicResource Border}'/>
    <Setter Property='Padding' Value='8,5'/>
  </Style>

  <Style TargetType='CheckBox'>
    <Setter Property='Foreground' Value='{DynamicResource Text}'/>
    <Setter Property='Cursor' Value='Hand'/>
    <Setter Property='FocusVisualStyle' Value='{StaticResource Focus}'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='CheckBox'>
          <DockPanel Background='Transparent'>
            <Border x:Name='box' Width='18' Height='18' CornerRadius='5' BorderThickness='1' VerticalAlignment='Center'
                    Background='{DynamicResource Surface}' BorderBrush='{DynamicResource ScrollHover}'>
              <Path x:Name='tick' Data='M4,8.2 L7,11.2 L12.2,5' Stroke='{DynamicResource AccentText}' StrokeThickness='2'
                    StrokeStartLineCap='Round' StrokeEndLineCap='Round' StrokeLineJoin='Round' Visibility='Collapsed'/>
            </Border>
            <ContentPresenter Margin='8,0,0,0' VerticalAlignment='Center' RecognizesAccessKey='True'/>
          </DockPanel>
          <ControlTemplate.Triggers>
            <Trigger Property='IsMouseOver' Value='True'>
              <Setter TargetName='box' Property='BorderBrush' Value='{DynamicResource Accent}'/>
            </Trigger>
            <Trigger Property='IsChecked' Value='True'>
              <Setter TargetName='tick' Property='Visibility' Value='Visible'/>
              <Setter TargetName='box' Property='Background' Value='{DynamicResource Accent}'/>
              <Setter TargetName='box' Property='BorderBrush' Value='{DynamicResource Accent}'/>
            </Trigger>
            <Trigger Property='IsEnabled' Value='False'>
              <Setter Property='Opacity' Value='0.45'/>
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <!-- ============ Slim scroll bars ============ -->
  <Style x:Key='ScrollPage' TargetType='RepeatButton'>
    <Setter Property='Focusable' Value='False'/>
    <Setter Property='IsTabStop' Value='False'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='RepeatButton'><Border Background='Transparent'/></ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
  <Style x:Key='ScrollThumb' TargetType='Thumb'>
    <Setter Property='IsTabStop' Value='False'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='Thumb'>
          <Border Background='Transparent'>
            <Border x:Name='bar' Margin='3' CornerRadius='3' Background='{DynamicResource Scroll}'/>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property='IsMouseOver' Value='True'>
              <Setter TargetName='bar' Property='Background' Value='{DynamicResource ScrollHover}'/>
            </Trigger>
            <Trigger Property='IsDragging' Value='True'>
              <Setter TargetName='bar' Property='Background' Value='{DynamicResource ScrollHover}'/>
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
  <Style TargetType='ScrollBar'>
    <Setter Property='Background' Value='Transparent'/>
    <Setter Property='Width' Value='12'/>
    <Setter Property='MinWidth' Value='12'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='ScrollBar'>
          <Grid Background='{TemplateBinding Background}'>
            <Track x:Name='PART_Track' IsDirectionReversed='True'>
              <Track.DecreaseRepeatButton><RepeatButton Style='{StaticResource ScrollPage}' Command='ScrollBar.PageUpCommand'/></Track.DecreaseRepeatButton>
              <Track.Thumb><Thumb Style='{StaticResource ScrollThumb}' MinHeight='36'/></Track.Thumb>
              <Track.IncreaseRepeatButton><RepeatButton Style='{StaticResource ScrollPage}' Command='ScrollBar.PageDownCommand'/></Track.IncreaseRepeatButton>
            </Track>
          </Grid>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
    <Style.Triggers>
      <Trigger Property='Orientation' Value='Horizontal'>
        <Setter Property='Width' Value='Auto'/>
        <Setter Property='MinWidth' Value='0'/>
        <Setter Property='Height' Value='12'/>
        <Setter Property='MinHeight' Value='12'/>
        <Setter Property='Template'>
          <Setter.Value>
            <ControlTemplate TargetType='ScrollBar'>
              <Grid Background='{TemplateBinding Background}'>
                <Track x:Name='PART_Track'>
                  <Track.DecreaseRepeatButton><RepeatButton Style='{StaticResource ScrollPage}' Command='ScrollBar.PageLeftCommand'/></Track.DecreaseRepeatButton>
                  <Track.Thumb><Thumb Style='{StaticResource ScrollThumb}' MinWidth='36'/></Track.Thumb>
                  <Track.IncreaseRepeatButton><RepeatButton Style='{StaticResource ScrollPage}' Command='ScrollBar.PageRightCommand'/></Track.IncreaseRepeatButton>
                </Track>
              </Grid>
            </ControlTemplate>
          </Setter.Value>
        </Setter>
      </Trigger>
    </Style.Triggers>
  </Style>

  <!-- ============ Right-click menus ============ -->
  <Style TargetType='ContextMenu'>
    <Setter Property='Foreground' Value='{DynamicResource Text}'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='ContextMenu'>
          <Border Background='{DynamicResource Surface}' BorderBrush='{DynamicResource Border}' BorderThickness='1' CornerRadius='8' Padding='4'>
            <ScrollViewer VerticalScrollBarVisibility='Auto'>
              <StackPanel IsItemsHost='True' KeyboardNavigation.DirectionalNavigation='Cycle'/>
            </ScrollViewer>
          </Border>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
  <Style TargetType='MenuItem'>
    <Setter Property='Foreground' Value='{DynamicResource Text}'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='MenuItem'>
          <Border x:Name='bd' Background='Transparent' CornerRadius='5' Padding='10,7'>
            <DockPanel>
              <ContentPresenter ContentSource='Icon' Margin='0,0,10,0' VerticalAlignment='Center'/>
              <ContentPresenter ContentSource='Header' VerticalAlignment='Center' RecognizesAccessKey='True'/>
            </DockPanel>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property='IsHighlighted' Value='True'>
              <Setter TargetName='bd' Property='Background' Value='{DynamicResource Hover}'/>
            </Trigger>
            <Trigger Property='IsEnabled' Value='False'>
              <Setter TargetName='bd' Property='Opacity' Value='0.45'/>
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <Style TargetType='TreeViewItem'>
    <Setter Property='Foreground' Value='{DynamicResource Text}'/>
    <Setter Property='Padding' Value='4,3'/>
  </Style>

</ResourceDictionary>";
    }
}
