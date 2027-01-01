# Design system

The design system is the set of shared WPF resources that every view uses for spacing, type, colour, icons and the
empty and status states. It lives in `src/NexGrades/NexGrades.App/DesignSystem/`. It holds no business rules. For
those, see [where the rules live](README.md#where-the-rules-live).

## Purpose and scope

- One spacing scale, one type ramp and one colour rule, so every page looks like one app in the Light and Dark
  themes.
- It covers the App's XAML resources. The theme itself is not part of it: `App.xaml` starts the WPF-UI Dark
  theme, and `WpfThemeApplier` applies the saved choice (System, Light or Dark).
- Fourteen views merge the design system: the feature pages, `MainWindow`, `YearLockBar` and the two dialogs
  `UnlockYearDialog` and `ExportNotesDialog`. Some literal values remain in views. See [Known gaps](#known-gaps).

## Files

| File | Contents |
|---|---|
| `Tokens.xaml` | Values only: spacing, margins, paddings, sizes, the radius and the font face. Keys start with `Ng.`. |
| `Styles.xaml` | Merges `Tokens.xaml` and holds the shared styles. |
| `DesignSystem.xaml` | Merges `Styles.xaml` and declares the shared converters. This is the one file a view merges. |

The converters are `BooleanToVisibilityConverter` (WPF's own class), `InverseBooleanToVisibilityConverter` and
`NonEmptyStringToVisibilityConverter` (in `NexGrades.App.Core`). Only `DesignSystem.xaml` declares them. A view
must not declare its own copy.

## Wiring

### Each view merges the file itself

Every view merges `DesignSystem.xaml` into its own resources. A page does this in `Page.Resources`:

```xml
<Page.Resources>
    <ResourceDictionary>
        <ResourceDictionary.MergedDictionaries>
            <ResourceDictionary Source="/NexGrades.App;component/DesignSystem/DesignSystem.xaml" />
        </ResourceDictionary.MergedDictionaries>
    </ResourceDictionary>
</Page.Resources>
```

`App.xaml` merges only the WPF-UI theme and `Shell/ShellControlStyles.xaml`. It does not merge the design system, so
a view gets these keys only from its own merge. The reasons:

- The tests share one `Application`. `XamlLoadTests` creates each view under a test application that holds the
  WPF-UI theme, the WPF-UI control styles and `ShellControlStyles.xaml`, but never `DesignSystem.xaml`. The
  application is created once and shared by the tests of the run. `StudentPage` notes that the page must build
  without the `App.xaml` resources.
- Views stay self-contained. A page that merges its own dictionary builds the same way wherever it is hosted and
  does not depend on what `App.xaml` happens to hold.

A missing `StaticResource` throws while the view loads. `XamlLoadTests` therefore fails for a view that uses a key
it does not merge.

### StaticResource or DynamicResource

- Use `StaticResource` for `Ng.*` keys (tokens, styles and converters). They do not change at run time.
- Use `DynamicResource` for every theme brush. A brush must update when the user switches theme.

### Pitfalls

- **A style cannot target `ui:TextBlock`.** WPF-UI replaces the `Style` of a `ui:TextBlock` at run time, so a style
  that sets `Visibility` on one never applies. No style in this design system targets `ui:TextBlock`. Set the type
  with `FontTypography` and `Appearance` on the element, and bind `Visibility` directly.
  `XamlSourceRulesTests` fails for an inline or keyed style that sets `Visibility` on a `ui:TextBlock`.
- **No `BasedOn` with `DynamicResource`.** `BasedOn` takes a `StaticResource` or a type. A `DynamicResource` there
  fails when the view loads. The shared styles that extend a WPF-UI style use
  `BasedOn="{StaticResource {x:Type ui:Card}}"` and the like.

## Text and localization

Every piece of visible text comes from a resource file, through `{loc:Text <Key>}` in XAML. A view does not set a
literal `Text`, `Content`, `Header`, `ToolTip`, `Placeholder` or `AutomationProperties.Name`; the product name
`NexGrades` is the one exception. The `loc` namespace is
`xmlns:loc="clr-namespace:NexGrades.App.Localization"`. The keys, the files and the rules for adding text are in
[UI text and localization](ui-text-and-localization.md). `XamlSourceRulesTests` fails for a literal text attribute,
and `ResourceKeyUsageTests` fails for a `{loc:Text}` key that does not exist or is not used.

A design must hold in German. German text is about 30% longer than English, so check every new layout with the German
text as well as the English:

- No fixed width on a button, a column or a label that only fits the English text. Use `MinWidth` or let the control
  size to its content.
- Wrap a long label or a caption (`TextWrapping="Wrap"`) rather than clip it. It cannot wrap in a horizontal
  `StackPanel`, which offers unlimited width: use a `WrapPanel`, a `DockPanel` or a `Grid` column.
- A `ui:Button` or a column header can grow.
- Check the window at about 900 × 600 with the German text, as well as the English text, under
  [Tests and checks](#tests-and-checks).

## Tokens

| Key | Value | Used for |
|---|---|---|
| `Ng.Space.XS`, `S`, `M`, `L`, `XL` | 4, 8, 16, 24, 32 | The spacing scale. The keys are defined, but no view references them yet. |
| `Ng.Margin.Page` | 24 on all sides | The page margin, set by `Ng.PageRoot` |
| `Ng.Margin.ActionBar` | 0,16,0,8 | Around an action bar (`Ng.ActionBar`) |
| `Ng.Margin.ActionItem` | 0,0,8,8 | Each button in an action bar |
| `Ng.Margin.Block` | 0,0,0,16 | Between blocks: cards, form fields and the page header |
| `Ng.Margin.Section` | 0,0,0,24 | Between sections (`Ng.Section`) |
| `Ng.Margin.Related` | 0,0,0,8 | Between related controls, and below a heading |
| `Ng.Margin.Tight` | 0,0,0,4 | Between a label and its field, and below a page title |
| `Ng.Margin.InlineGap` | 0,0,8,0 | Between controls side by side |
| `Ng.Margin.Tile` | 0,0,16,16 | The gap after a tile card (`Ng.Card.Tile`) |
| `Ng.Margin.ColumnStart` | 16,0,0,0 | The left edge of a second column |
| `Ng.Padding.Card` | 16 | Inside a card or an item surface |
| `Ng.Padding.Cell` | 8,4 | Inside a grade sheet cell |
| `Ng.Margin.CellText` | 12,0 | The text inset of a data grid cell (`Ng.DataGridText`); 12 lines it up with the WPF-UI column header. It is on the 4 grid (`DesignSystemRulesTests` enforces multiples of 4) but off the 8 grid |
| `Ng.Radius.Control` | 4 | The corner radius of an item surface |
| `Ng.Size.RowHeight` | 32 | The minimum height of a data grid row and a grade cell |
| `Ng.Size.FormMaxWidth` | 480 | The widest form (`Ng.FormPanel`) |
| `Ng.Size.TileWidth` | 320 | The width of a tile card (`Ng.Card.Tile`) |
| `Ng.Size.MultilineMinHeight`, `MultilineMaxHeight` | 72, 120 | The height range of a multi-line text box |
| `Ng.FontFamily` | Segoe UI Variable Text, Segoe UI | The font face, used by `Ng.PageRoot`. The file's comment says it matches the WPF-UI content font. |

The `Ng.Space.*` scale has no step of 12 (it runs 4, 8, 16, 24, 32), although 12 is a valid multiple of 4. Use the keys above, not a literal number, and add a token when you need a value that
is not here (see [When to add a token or a style](#when-to-add-a-token-or-a-style)).

## Type ramp

Set the type with `FontTypography` and never with `FontSize`. The ramp has five steps. Each element uses one of
them:

| Step | Used for | Example |
|---|---|---|
| `Title` | The page title, the header text of `Ng.PageHeader` | Every page |
| `Subtitle` | Section headings (`Ng.Section`), an editor title inside a card, a subject name in the student's grades | `ClassPage`, `StudentPage` |
| `BodyStrong` | Group headings in a form, setting names, a final grade or average, a column title in the grade sheet, a bucket name | `SettingsPage`, `StudentPage`, `GradeSheetPage` |
| `Body` | Text, form labels (`Ng.FormField`), empty-state messages (`Ng.EmptyState`), note text and dates | `Ng.FormField`, `Ng.EmptyState` |
| `Caption` | Hints, validation messages, metadata, setting descriptions (`Ng.SettingHeader`) and grade sheet column sub-headers | `StudentPage` validation text |

Secondary text sets `Foreground="{DynamicResource Ng.Brush.TextSecondary}"` (not `Appearance="Secondary"`, whose light-theme colour is too faint for small text: 6.2:1 on a white card, against 9.0:1 for this brush; in the dark theme both pass). This is the usual look of a hint or metadata. The page title uses the
primary colour.

### Tabular figures

Numbers that must line up use tabular figures: `Typography.NumeralAlignment="Tabular"`. The views set it in three
places:

- `Ng.DataGridText.Numeric`, the element style of a numeric data grid column. It also right-aligns the text.
- The subjects list of the student's Grades tab (`StudentPage`).
- The grade sheet grid (`GradeSheetPage`).

Grades, averages and counts are the numbers this applies to. A new numeric column uses `Ng.DataGridText.Numeric`.

### Known exceptions to "never FontSize"

- `Ng.PageRoot` sets `TextElement.FontSize` to the WPF-UI content size (`ControlContentThemeFontSize`). It is a
  theme value, not a literal.
- The in-cell marks of the grade sheet set `FontSize="14"` on their icon. See [Known gaps](#known-gaps).

## Semantic colours

All colours are theme brushes, used through `DynamicResource`. No XAML file in the App contains a hex colour; the
`DesignSystemRulesTests` check fails for one.

| Meaning | Brush | Also shown by |
|---|---|---|
| Default text | `TextFillColorPrimaryBrush` | Nothing extra |
| Hints and metadata | `Ng.Brush.TextSecondary` (`TextFillColorPrimary` at 80%) | The `Caption` step |
| Disabled, voided, not enrolled or exempt | `TextFillColorDisabledBrush` with `SubtleFillColorSecondaryBrush` as the cell fill | A symbol (`Subtract16`, `Prohibited16`, `DismissCircle16`), italic text for a row of an exempt or left student, the "Voided" caption, and the 0.6 opacity of a voided grade on the student page |
| Error | `SystemFillColorCriticalBrush` | A 2-pixel border and an `ErrorCircle16` symbol on an invalid grade cell. The cell tooltip gives the reason. |
| Caution | `SystemFillColorCautionBrush` | The "Exempt" badge on the student page. `Ng.Icon.Caution` colours a `Warning24` icon in front of a failed close on the school year page. |
| Success | `SystemFillColorSuccessBrush` | `Ng.Icon.Success` colours a `CheckmarkCircle24` icon: the "done" state and the "nothing is blocking the close" line on the school year page |
| Closed or unlocked year | A `ds:AccessibleInfoBar` in `YearLockBar` | A lock icon and text |
| Keyboard focus | `AccentFillColorDefaultBrush` | A 2-pixel border on a grade cell |
| Selected grade cell | `ControlFillColorSecondaryBrush` | The cell fill |
| Grid row, hovered or selected | WPF-UI's themed row style: transparent, with the `ListViewItemBackgroundPointerOver` fill on hover and on selection, and an accent pill when selected | `Ng.DataGridRow` is based on WPF-UI's `DefaultDataGridRowStyle` and sets only the row margin to 0. Neither `Ng.DataGridRow` nor `Ng.DataGrid` sets a selection brush. A new row style must use the same base, never the system `DataGridRow` style, which paints rows white with light text in dark mode. The grade sheet (`GradeSheetPage`) uses `Ng.DataGrid` with `SelectionUnit="Cell"`, so its rows inherit `Ng.DataGridRow` but are never selected and only the row hover fill applies there. |
| Lines and borders | `ControlStrokeColorDefaultBrush` | Borders of cards and item surfaces |
| Card and item background | `CardBackgroundFillColorSecondaryBrush` | `Ng.Surface.Item` |

Rules that follow from the table:

- **Colour is for states only.** Colour marks an error, a voided item, a closed year or a disabled item. It is never
  the only signal: each state also has a text or an icon.
- **Grades are never coloured by value.** The scale is lower-is-better, so no colour, bar or icon implies that a
  higher value is better. A grade shows as its token, such as "2-".
- **Accent carries no meaning.** The App sets no accent colour of its own. The accent brushes come from the WPF-UI
  theme. They mark the primary button and the keyboard focus, and nothing else.

## Page skeleton

Every page root is a `Grid` with the `Ng.PageRoot` style. The style sets the 24 page margin and the font face. The
root is never a `StackPanel`, because a `DataGrid` in a `StackPanel` gets unlimited height and loses its scroll and
virtualization.

Rows, top to bottom:

1. The header, `Auto`. A `HeaderedContentControl` with `Ng.PageHeader`.
2. The action bar, `Auto`. A `WrapPanel` with `Ng.ActionBar`. The main action comes first and uses
   `Appearance="Primary"`.
   A button beside a taller element sets `VerticalAlignment`, or it stretches to that height: `Bottom` next to a
   labelled field (`Ng.FormField`), so it lines up with the input, and `Center` next to text.
3. Optional status rows, `Auto`. For example, the year lock bar.
4. The content, `*`. A grid, a form in a `ScrollViewer`, or a list.

The `Ng.PageRoot` comment describes a five-row layout with a status row and a footer. The pages use three to six
rows, and the content always sits in the `*` row. See [Known gaps](#known-gaps).

```xml
<Grid Style="{StaticResource Ng.PageRoot}">
    <Grid.RowDefinitions>
        <RowDefinition Height="Auto" />
        <RowDefinition Height="Auto" />
        <RowDefinition Height="*" />
    </Grid.RowDefinitions>

    <HeaderedContentControl Grid.Row="0"
                            Header="{Binding ViewModel.Title}"
                            Style="{StaticResource Ng.PageHeader}" />

    <WrapPanel Grid.Row="1" Style="{StaticResource Ng.ActionBar}">
        <ui:Button Margin="{StaticResource Ng.Margin.ActionItem}"
                   Appearance="Primary"
                   IsDefault="True"
                   Content="{loc:Text Common_Save}"
                   Icon="{ui:SymbolIcon Save24}"
                   Command="{Binding ViewModel.SaveCommand}" />
        <ui:Button Margin="{StaticResource Ng.Margin.ActionItem}"
                   IsCancel="True"
                   Content="{loc:Text Common_Cancel}"
                   Icon="{ui:SymbolIcon Dismiss24}"
                   Command="{Binding ViewModel.CancelCommand}" />
    </WrapPanel>

    <ScrollViewer Grid.Row="2" VerticalScrollBarVisibility="Auto">
        <!-- The form or the sections -->
    </ScrollViewer>
</Grid>
```

`PageHeader` takes an optional caption in its `Content`. The grade sheet uses it for the school year, as a
`ui:TextBlock` with `FontTypography="Body"` and `Foreground="{DynamicResource Ng.Brush.TextSecondary}"`. A header without a caption passes no
content.

## Shared styles

All keys are defined in `Styles.xaml`.

| Key | Target | What it does | Notes |
|---|---|---|---|
| `Ng.PageRoot` | `Grid` | The page margin, the font face and the body font size | The root of every page |
| `Ng.PageHeader` | `HeaderedContentControl` | The page title in `Title`, and an optional caption | Not a tab stop |
| `Ng.ActionBar` | `WrapPanel` | A horizontal row of buttons with the action bar margin | Buttons inside use `Ng.Margin.ActionItem` |
| `Ng.Card` | `ui:Card` | 16 padding and a 16 bottom margin | Groups related fields |
| `Ng.Card.Tile` | `ui:Card` | A fixed-width card (320) with the `Ng.Margin.Tile` margin (16 right and bottom) | Extends `Ng.Card`. The grade sheet uses it as a base. |
| `Ng.Section` | `HeaderedContentControl` | A `Subtitle` heading above the content, with a 24 bottom margin | Not a tab stop |
| `Ng.FormPanel` | `ds:FormPanel` (a `StackPanel`, `NexGrades.App/DesignSystem/FormPanel.cs`) | Fills the width it gets up to `Ng.Size.FormMaxWidth` (480), left aligned, and shrinks below that | A plain left-aligned `StackPanel` shrinks to its content (a tiny text box) and a fixed width overflows narrow containers, so `FormPanel` measures against the smaller of the container width and 480. Use `<ds:FormPanel Style="{StaticResource Ng.FormPanel}">` with `xmlns:ds="clr-namespace:NexGrades.App.DesignSystem"` |
| `Ng.FormField` | `HeaderedContentControl` | A `Body` label above the field, with a 16 bottom margin | The label is not a tab stop; the field inside is |
| `Ng.TextBox.Multiline` | `ui:TextBox` | Wraps, accepts Enter, scrolls, and is 72 to 120 high | Used for comments and notes |
| `Ng.EmptyState` | `ContentControl` | A secondary `Body` message | Not a tab stop |
| `Ng.EmptyState.WhenNoItems` | `ContentControl` | Shows the message while the collection in `Tag` is empty | Extends `Ng.EmptyState`. Used on the grade sheet, which has no loaded flag. |
| `Ng.EmptyState.WhenNoItemsAfterLoad` | `ContentControl` | Shows the message while the collection in `Tag` is empty and `ViewModel.HasLoaded` is true | Extends `Ng.EmptyState`. Used on the Classes, Students and Subjects overviews. |
| `Ng.DataGrid` | `ui:DataGrid` | Read-only, single row selection (the grade sheet overrides the selection unit to `Cell`, see [Semantic colours](#semantic-colours)), 32 row height, no add, delete or row resizing (columns can still be resized). Its `RowStyle` is `Ng.DataGridRow`, which uses WPF-UI's row look (see [Semantic colours](#semantic-colours)). | Overview grids and the grade sheet extend it |
| `Ng.DataGridText` | `TextBlock` (element style) | Horizontal margin `Ng.Margin.CellText`, vertically centred | For every `DataGridTextColumn`; the library margin otherwise makes rows taller than 32 |
| `Ng.DataGridText.Numeric` | `TextBlock` (element style) | Extends `Ng.DataGridText`; right aligned, with tabular figures | For numeric columns |
| `Ng.Surface.Item` | `Border` | A bordered item surface with 16 padding and a corner radius of 4 | Used by a school year row |
| `Ng.SettingsCard` | `ui:CardControl` | An 8 bottom margin | Settings cards |
| `Ng.SettingHeader` | `HeaderedContentControl` | A setting name in `BodyStrong`, with an optional `Caption` description | Used as `CardControl.Header` |
| `Ng.Icon.Success`, `Ng.Icon.Caution`, `Ng.Icon.Critical` | `ui:SymbolIcon` | The foreground of a status icon | `Ng.Icon.Critical` is defined, but no view uses it yet |

Short usage examples:

```xml
<HeaderedContentControl Header="{loc:Text Students_Overview_FirstName_Header}"
                        Style="{StaticResource Ng.FormField}">
    <ui:TextBox AutomationProperties.Name="{loc:Text Students_Overview_FirstName_Header}"
                Text="{Binding ViewModel.FirstName, UpdateSourceTrigger=PropertyChanged}" />
</HeaderedContentControl>
```

```xml
<ContentControl Tag="{Binding ViewModel.Classes}"
                Content="{loc:Text Classes_Overview_Empty}"
                Style="{StaticResource Ng.EmptyState.WhenNoItemsAfterLoad}" />
```

The `Tag` binding is the collection itself. The empty state reads `Tag.Count` through a `RelativeSource`, so the
message appears when the collection has no items. `WhenNoItemsAfterLoad` also needs `ViewModel.HasLoaded` to be true,
so a list that is still loading shows no message. A view model sets `HasLoaded` only once its first load has finished,
or has failed. On the Classes overview, a load that a newer one has superseded does not set it.

## Data grids

- An overview grid uses `ui:DataGrid` with `Ng.DataGrid`, which sets the read-only, single-row and 32-pixel
  behaviour. Columns have explicit headers in real text.
- Every text column uses `ElementStyle="{StaticResource Ng.DataGridText}"`, so the library text margin does not
  make rows taller than 32. A numeric column uses `Ng.DataGridText.Numeric` instead.
- The grid sits in a `*` row, so it scrolls and stays virtualized.
- A grid row keeps WPF-UI's row style. A new row style for a grid must be based on `DefaultDataGridRowStyle`, never
  on the system `DataGridRow` style: a row based on it turns white with light text in dark mode.
- An empty overview uses `Ng.EmptyState.WhenNoItemsAfterLoad` above the grid, with a message that names the action that
  fills the list. The overview pages wait for `ViewModel.HasLoaded`, so the message does not show before the first load.
- The grade sheet is the exception. It is editable, selects single cells and shows marks in its cells. It
  overrides `Ng.DataGrid` locally, and its cells use `GradeSheetCellBase`, which applies `Ng.Padding.Cell` and
  `Ng.Size.RowHeight`. These grade cell styles stay on the page. They are not shared.

```xml
<ui:DataGrid Style="{StaticResource Ng.DataGrid}"
             ItemsSource="{Binding ViewModel.Classes}"
             SelectedItem="{Binding ViewModel.SelectedClass}">
    <ui:DataGrid.Columns>
        <!-- Every header is a {loc:Text} key from the area's resource file. Replace <Area> and <Column> with real names. -->
        <DataGridTextColumn Header="{loc:Text Classes_Grid_Name_Header}" Binding="{Binding Name}" />
        <DataGridTextColumn Header="{loc:Text <Area>_Grid_<Column>_Header}" Binding="{Binding StudentCount}"
                            ElementStyle="{StaticResource Ng.DataGridText.Numeric}" />
    </ui:DataGrid.Columns>
</ui:DataGrid>
```

## Icons

Icons are `ui:SymbolIcon` from `SymbolRegular`. Use the 24 variant for buttons and page icons. The in-cell marks of
the grade sheet are the only exception: they use the 16 variant with `FontSize` 14 on the icon.

One icon stands for one meaning across the app. The table lists the icons in use.

| Meaning | Icon | Where it is used |
|---|---|---|
| Add | `Add24` | "Add" buttons on the overview pages, add grade, add note |
| Edit | `Edit24` | Edit class, student, subject, grade and note |
| Save | `Save24` | Save buttons |
| Cancel, or close an editor | `Dismiss24` | Cancel buttons |
| Void (reversible) | `DismissCircle24` | Void grade and assessment; `DismissCircle16` in the grade sheet |
| Restore | `ArrowUndo24` | Restore grade, note and assessment; `ArrowUndo16` in the grade sheet |
| Archive | `Archive24` | Archive note |
| Back | `ArrowLeft24` | Back buttons |
| Teacher's final grade override | `Pin24` on the student page, `Pin16` in the grade sheet | The override marker |
| Exempt | `Prohibited16` | The grade sheet cell of an exempt student |
| Unlocked or closed year | `LockOpen24`, `LockClosed24` | `YearLockBar` and the school year page |
| Warning, or a failed step | `Warning24` | The failed close on the school year page |
| Done, or nothing blocking | `CheckmarkCircle24` | The done state and the result of a close on the school year page |
| Open the grade sheet | `Table24` | The "Grades" button on the class page |
| Export | `ArrowExportUp24` (subject overview), `ArrowDownload24` (notes) | See [Known gaps](#known-gaps) |
| Students, Settings (navigation) | `People24`, `Settings24` | The sidebar |
| Settings items | `Folder24`, `FolderOpen24`, `DocumentText24`, `PaintBrush24`, `ArrowSync24` | `SettingsPage` |

An icon-only button needs `AutomationProperties.Name` and a `ToolTip`, as the edit and void buttons of a grade on
the student page have.

## Empty, loading and status states

- **Empty list.** Use `Ng.EmptyState` as the base, and show it with `Ng.EmptyState.WhenNoItemsAfterLoad` on a page that
  has `ViewModel.HasLoaded`, or with `Ng.EmptyState.WhenNoItems` on a page that has none (the grade sheet).
  The message is a whole sentence that names the action that fills the list, for example "No classes yet. Use Add
  class to create one."
- **Loading.** Use an indeterminate `ui:ProgressRing` with an `AutomationProperties.Name` that says what loads, for
  example "Loading grades". It sits next to the action bar or in the content. The loading state does not yet
  disable the action bar on every page (see [Known gaps](#known-gaps)).
- **Problem that stays on the page.** Use a `ds:AccessibleInfoBar` at the top of the content, never `ui:InfoBar` (see
  [Accessibility](#accessibility)). The closed-year banner in `YearLockBar` is one. The grade sheet shows an
  informational one when no sheet is available. Put a button beside the bar, as `YearLockBar` does, never inside it:
  the WPF-UI template does not show its `Content`. Put the bar first, with the button after it in a `Grid` column, so
  the tab and screen-reader order tells what the button is for before it offers it. `XamlSourceRulesTests` checks the
  element and its content.
- **Validation.** When Save is disabled, a `Caption` `Secondary` text next to the field says why, as on the student
  and class pages.
- **Result of an action.** A snackbar, shown through `ISnackbarService`, as the view models do. See
  [AGENTS.md](../../AGENTS.md).
- **Confirmation.** A content dialog. Leaving a page with unsaved input uses the shared dialog in
  [navigation and leave guards](navigation-and-leave-guards.md).

## Accessibility

Screen reader names and automation ids are part of each view. `AccessibilityRulesTests` and `AutomationNameTests`
check the rules below (see [Tests and checks](#tests-and-checks)).

- **Nothing behind a dialog is offered.** While a content dialog is shown, `DialogShield` in `MainWindow.xaml` takes
  everything the dialog lies over, except the title bar, out of the UI Automation tree. Every dialog uses the one
  dialog host, so a new dialog or page needs nothing. Put shell content that a dialog lies over inside the shield.
  Nothing is disabled, so the look, enabled states and typed input stay. The limit of this: a client that found an
  element before the dialog opened can still operate it, because WPF refuses such a call only for a disabled element.
  Sidebar entries and the Back button refuse it themselves, and WPF-UI suppresses commands from behind a dialog,
  such as the back gestures, so the page cannot change under a dialog.

- **Information bars say their text.** WPF-UI's `ui:InfoBar` has no automation peer, and WPF leaves the texts of its
  template out of the control view, which screen readers use. Every bar is therefore a `ds:AccessibleInfoBar`: a
  status bar named after its title and message (`Common_InfoBar_Name_Format`). A bar without a title is introduced by
  its `AutomationProperties.Name`, if it has one. A closed bar is not offered. The bar is a polite live region
  (`LiveSetting`) and reports a change when it appears or its text changes while a screen reader listens, for example
  when a school year is unlocked or locked on the open page.
- **Every list is named.** Each `DataGrid`, `ListView` and `ListBox` has an `AutomationProperties.Name` that is a
  `{loc:Text}` key or a binding. A literal name fails `AccessibilityRulesTests`.
- **Every row is named after its record.** A row or cell gets its name from a computed `AutomationName` property on
  its row type, bound in a per-grid `RowStyle` or `CellStyle`, or in the shared `ItemContainerStyle` of a plain
  `ItemsControl` (see **Items of a plain `ItemsControl`** below). That style is based on `Ng.DataGridRow`, which
  stays generic (it only sets the row margin). The row types with `AutomationName` are `ClassRow`,
  `ClassStudentRow`, `StudentRow`, `NoteRow`, `GradeSheetRow`, `GradeSheetColumn`, `StudentSubjectRow`,
  `StudentBucketRow`, `StudentGradeRow`, `SubjectRow`, `SubjectInstanceRow`, `SelectableItem`, `ClassChoiceRow` and
  `ReadinessItemRow`. `BucketTemplateRow` instead has one name per control (`NameAutomationName`,
  `WeightAutomationName`, and so on), because its row holds several buttons.
  The grade sheet's cells are the exception. Each cell outside the student column is named
  `<student>, <column>, <value or empty>`: `DataGridColumnsBehavior` binds the name to the row's student name and the
  cell's displayed text through `GradeSheetCellNameConverter`, so it follows an edit. A cell whose grade is voided, or
  whose assessment is voided, ends in `voided` (`gestrichen` in German). The converter takes the cell's `IsVoided`
  (`GradeCellViewModel.IsVoided`) as its third input. The formatter is `GradeSheetColumn.CellAutomationName`. The
  student column's cell keeps the student name from `GradeSheetCellBase`.
- **Do not name rows with `ToString`.** A record's default `ToString` prints every property, pupil data included.
  No row type overrides it; the name is computed in `AutomationName`.
- **Combo box items** get their name from the shared `ItemContainerStyle`s in `DesignSystem/Styles.xaml`:
  `Ng.ComboBoxItem.Label` (binds `Label`), `Ng.ComboBoxItem.Name` (`Name`), `Ng.ComboBoxItem.Path` (`Path`) and
  `Ng.ComboBoxItem.DisplayText` (`DisplayText`). Pick the one that matches the property the item shows.
- **Items of a plain `ItemsControl`** get their name from `Ng.ItemsControlItem.AutomationName`, set as the
  `ItemContainerStyle`. It binds `AutomationName`. An item that exposes `Label` instead uses
  `Ng.ItemsControlItem.Label`. Without one of these styles the container is a bare `ContentPresenter`, and UI
  Automation falls back to the item's `ToString()`. So the item type exposes the property, overrides no `ToString`,
  and its name is readable text, never a dump of its properties, its type name or an id.
  `ItemsControlAutomationNameTests` checks the names of the lists it covers.
- **A name of several parts is one resource key.** Put the whole phrase in one `..._A11y_Format` key with
  placeholders and read it with `TextResources.Format`, so German can word it differently. Do not join pieces in
  code. Each key exists in English and German.
- **Automation ids are fixed literals.** Set them as literal strings in XAML, never bound and never inside a
  `DataTemplate`, where they would repeat for every item. Each id is unique within its file and has the form
  `<Area>.<Control>`: PascalCase segments separated by dots, matching `^[A-Z][A-Za-z0-9]*(\.[A-Z][A-Za-z0-9]*)+$`,
  for example `Class.Save` or `GradeSheet.Detail.Save`. The areas in use are `Nav`, `Shell`, `Home`, `Onboarding`,
  `Students`, `Student`, `Classes`, `Class`, `Subjects`, `Subject`, `GradeSheet`, `SchoolYear`, `Settings`,
  `YearLock`, and `Dialog.<Name>` for dialogs. The navigation items are `Nav.Home`, `Nav.Students`, `Nav.Classes`,
  `Nav.Subjects`, `Nav.SchoolYear` and `Nav.Settings`; the search box is `Nav.Search` (`MainWindow.xaml`).
- **Keep item collections in place.** A reload that replaces an item collection rebuilds its containers, and the UI
  Automation tree goes stale with them. After a joined date save on the class page, the roster reload also replaced
  the subjects, which rebuilt their `ItemsControl`. `ClassViewModel.ReloadRosterAsync` now reloads only the
  students, and it replaces only the changed rows when the same students stay in the same order.
- **Sidebar entries are list items that can be selected and invoked.** Both patterns open the page the way a mouse
  click does, so the leave guard asks as usual. The selected entry is the one of the open page, or of the overview the
  page was opened from. It does not change while a page asks whether it may be left.
- **How the sidebar gets its patterns.** The WPF-UI 4.3.0 template lists the entries in a plain `ItemsControl`. WPF
  reports each item of one through an internal peer (`ItemsControlItemAutomationPeer`, a `DataItem`) that passes on the
  name and id but no `SelectionItem` or `Invoke` pattern, so the WPF-UI peer of the entry stays hidden. An entry cannot
  change that; only its list chooses the peers. `GuardedNavigationView` therefore puts a `NavigationEntryList` in the
  place of both template lists after the template is applied, with the settings the template gave them. The template is
  not copied. The same applies to any plain `ItemsControl`: its items never offer a pattern, only the controls inside
  them do.

## Tests and checks

| Check | What it enforces |
|---|---|
| `XamlLoadTests` (`NexGrades.App.Tests/Composition`) | Creates every page and the shared views on an STA thread, under en-US and de-DE, with every resource read. A view that uses an unmerged key, a missing `{loc:Text}` key, or a `DynamicResource` in `BasedOn`, fails. Keys used only inside item, data or cell templates are not instantiated by the test, so it does not load them; `ResourceKeyUsageTests` still checks that they exist. |
| `XamlSourceRulesTests` (`NexGrades.App.Tests/Composition`) | Scans every App XAML file. It fails for a style that sets `Visibility` on a `ui:TextBlock`, for a literal text attribute (`Content`, `Text`, `ToolTip` and the like) or a `StringFormat` with literal text, and for a page title that equals its class name or looks like an identifier. It fails if no `ui:TextBlock` or no `{loc:Text}` is found, so the rule cannot pass without checking anything. It also fails for a file with an `IsDefault` or `IsCancel` button that has a `TextBox` whose `Text` binding lacks `UpdateSourceTrigger=PropertyChanged` (Enter and Escape would act on a stale value), and for an `InfoBar` with content, which its template does not show. It fails for a `ui:InfoBar` and for a `ds:AccessibleInfoBar` without a title and a message, which say nothing to a screen reader. |
| `AccessibleInfoBarTests` (`NexGrades.App.Tests/Composition`) | Checks the name, control type and live setting a `ds:AccessibleInfoBar` reports, that a closed bar is not reported, and that it takes the style of `ui:InfoBar`. |
| `ResourceKeyUsageTests` (`NexGrades.App.Tests/Localization`) | Scans the App's XAML and C# sources. It fails for a key that a source refers to but the neutral resx of its area does not have (a typo), for a key in a neutral resx that no source uses, and for literal UI text in the C# properties and `Show` arguments it lists. See [UI text and localization](ui-text-and-localization.md#tests). |
| `DesignSystemRulesTests` (`NexGrades.App.Tests/Composition`) | Scans every App XAML file outside `obj` and `bin`. It fails for three rules: a view (`Page`, `UserControl`, `ContentDialog` or `FluentWindow` root) that does not merge `DesignSystem.xaml` in its resources; a `Margin` or `Padding`, as an attribute, a setter or a `Thickness` resource, whose value is not a multiple of 4; and a hex colour in any attribute value or text. A markup extension such as `{StaticResource ...}` is not checked for spacing. Its test `NgDataGridRowStyle_IsBasedOn_WpfUiDefaultDataGridRowStyle` fails when `Ng.DataGridRow` is not based on `DefaultDataGridRowStyle`. |
| `AccessibilityRulesTests` (`NexGrades.App.Tests/Composition`) | Scans every App XAML file. It fails for a `DataGrid`, `ListView` or `ListBox` without a `{loc:Text}` or bound `AutomationProperties.Name`, and for an automation id that is not a literal of the shape in [Accessibility](#accessibility), is repeated in its file, or sits inside a `DataTemplate`. It fails if it finds fewer than 7 list controls or 40 ids, so it cannot pass without checking anything. It also requires the six navigation ids. |
| `AutomationNameTests` (`NexGrades.App.Tests/Features`) | Checks the `AutomationName` of the row types in English and German, including the fallbacks (a student without a class, an assessment without a date). It fails for a record dump (braces or `Id=`) in a name. |
| `GradeSheetCellAutomationNameTests` (`NexGrades.App.Tests/Features/Grades`) | Checks the name of a grade sheet cell (student, column, value, the empty word or `voided`) in English and German, and that the generated grid columns apply it to their cells. |
| `ItemsControlAutomationNameTests` (`NexGrades.App.Tests/Composition`) | Realizes the items of each plain `ItemsControl` list with its shared item style and reads the UI Automation name of each item. It fails for a missing name, a record dump, a type name or a `ToString` result. |
| `NavigationEntryListTests` (`NexGrades.App.Tests/Shell`) | Checks the sidebar's lists through their automation peers: patterns, control types, and the selected entry after navigating, going back and a cancelled navigation. It also compares both lists with a fresh copy of the WPF-UI template, and fails when a WPF-UI update sets something there that `NavigationEntryList` does not take over. `NavigationTests` in [`NexGrades.UiTests`](ui-tests.md) checks what another process sees. |
| `ButtonTemplateBindingTests` (`NexGrades.App.Tests/Shell`) | Guards the copied `ui:Button` template in `ShellControlStyles.xaml`. It also realizes buttons under both themes and fails when the style no longer builds on the WPF-UI style: wrong foreground for text or icon (enabled and disabled), wrong pointer-over or pressed brushes, or a default appearance other than Secondary. A restyled control keeps its base with a named `BasedOn` key; `{StaticResource {x:Type ...}}` in a style with that same key silently finds nothing. |
| `GradeSheetColumnHeaderTemplateTests` | The "Type 1–6 to override" hint shows only on the final grade column. |

`DesignSystemRulesTests` does not check which tokens a view uses, which brushes or named colours it uses, or any
`FontSize`. Review covers those.

The App is a GUI, so a change to a view also needs a manual check. From `src/NexGrades/`:

```sh
dotnet build NexGrades.slnx -warnaserror
dotnet test
dotnet run --project Aspire/NexGrades.AppHost
```

Then, in the running app:

1. Open Settings and set the theme to Light. Visit each page. Set it to Dark. Visit each page again. Set it to System.
2. Check that text is legible, that icons show, and that every state (voided, exempt, error, closed year) also shows
   text or an icon, not only a colour.
3. Resize the window to about 900 × 600. Nothing should be clipped, and the grids and panels should scroll.
4. Use the keyboard. The tab order should be logical, Enter saves a grade and Escape cancels it.

State in the pull request that the manual check was done.

## When to add a token or a style

Add a **token** to `Tokens.xaml` when a value is a spacing, size, radius or font face and a second view needs it.
The file's comment says to add the token before you use a new literal in a view. Keep the naming pattern:
`Ng.Margin.*`, `Ng.Padding.*`, `Ng.Size.*`, `Ng.Radius.*`.

Add a **style** to `Styles.xaml` when the same setters appear on more than one element or in more than one view.
Keep a style that serves one page in that page's own resources, with the page's name as a prefix, as the grade
sheet does.

Whatever you add:

- Use the `Ng.` prefix for a shared key. Page-local keys have no prefix.
- Do not add a style that targets `ui:TextBlock`.
- Do not use `DynamicResource` in `BasedOn`.
- Do not write a hex colour or a `FontSize`. Use a theme brush and a `FontTypography` step. A hex colour fails
  `DesignSystemRulesTests`.
- Do not rename a shared key without changing every view that uses it. A missing key fails `ResourceKeyUsageTests`,
  and it fails `XamlLoadTests` when the view loads.
- After you add a token or a style, run `dotnet test` and check the page in Light and Dark.

## Known gaps

The rules above are the target. These places do not follow them yet:

1. `GradeSheetPage.xaml` sets `FontSize="14"` on its in-cell marks. The marks use the 16 glyph variant.
2. Several views still use literal margins and paddings, which are multiples of 4, instead of the tokens.
   `DesignSystemRulesTests` accepts them, because it checks only the multiple of 4. Examples:
   `StudentPage.xaml`, `SchoolYearPage.xaml`, `SettingsPage.xaml`, `GradeSheetPage.xaml`. New and touched code uses
   the tokens.
3. `Ng.Space.*` and `Ng.Icon.Critical` are defined, and no view uses them.
4. The two export actions use different icons: `ArrowExportUp24` for the subject overview and `ArrowDownload24` for
   the notes export. One icon per meaning would make them the same.
5. The comment on `Ng.PageRoot` describes a five-row page. The pages use three to six rows, with the content in the
   `*` row.
6. The action bars of the grade sheet and other pages do not all disable while a load runs.
