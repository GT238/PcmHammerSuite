using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using PcmSuite.App.Pages.ReadWrite;
using PcmSuite.Tune;
using PcmSuite.Tuning.Core.Models;

namespace PcmSuite.App.Pages.Tune;

/// <summary>
/// The table definition editor: where a table sits in the BIN and how its bytes become numbers. The fields and their
/// checks are the engine's <see cref="DefinitionDraft"/>; this window moves them in and out of the boxes, and applies
/// the result into the session's definition ("Save as my definition" on the Tune page keeps it on disk).
/// </summary>
public partial class DefinitionEditorWindow : Window
{
    private readonly TuneViewModel viewModel;
    private readonly DefinitionDraft draft;

    public DefinitionEditorWindow(TuneViewModel viewModel, DefinitionDraft draft)
    {
        this.viewModel = viewModel;
        this.draft = draft;
        AvaloniaXamlLoader.Load(this);
        this.FillFromDraft();
    }

    private void FillFromDraft()
    {
        this.FindControl<TextBlock>("Heading")!.Text = this.draft.Original == null
            ? "A new table"
            : "Editing " + this.draft.Original.Name;

        this.FindControl<TextBox>("NameBox")!.Text = this.draft.Name;
        this.FindControl<TextBox>("CategoryBox")!.Text = this.draft.Category;
        this.FindControl<TextBox>("SubCategoryBox")!.Text = this.draft.SubCategory;
        this.FindControl<TextBox>("DescriptionBox")!.Text = this.draft.Description;
        this.FindControl<TextBox>("AddressBox")!.Text = this.draft.Address;
        this.FindControl<TextBox>("RowsBox")!.Text = this.draft.Rows;
        this.FindControl<TextBox>("ColumnsBox")!.Text = this.draft.Columns;
        this.FindControl<TextBox>("UnitsBox")!.Text = this.draft.Units;
        this.FindControl<TextBox>("DecimalsBox")!.Text = this.draft.Decimals;
        this.FindControl<TextBox>("EquationBox")!.Text = this.draft.Equation;
        this.FindControl<TextBox>("MaskBox")!.Text = this.draft.Mask;
        this.FindControl<CheckBox>("IsSignedBox")!.IsChecked = this.draft.IsSigned;
        this.FindControl<CheckBox>("IsLittleEndianBox")!.IsChecked = this.draft.IsLittleEndian;

        this.FillBits(this.FindControl<ComboBox>("ElementBitsBox")!, this.draft.ElementBits);
        this.FillAxis(this.FindControl<ComboBox>("XModeBox")!, this.FindControl<ComboBox>("XBitsBox")!, this.draft.X);
        this.FillAxis(this.FindControl<ComboBox>("YModeBox")!, this.FindControl<ComboBox>("YBitsBox")!, this.draft.Y);
    }

    private void FillBits(ComboBox box, int bits)
    {
        if (box.Items.Count == 0)
        {
            box.Items.Add(8);
            box.Items.Add(16);
            box.Items.Add(32);
        }

        box.SelectedItem = bits;
    }

    private void FillAxis(ComboBox modeBox, ComboBox bitsBox, AxisDraft axis)
    {
        if (modeBox.Items.Count == 0)
        {
            modeBox.Items.Add("Numbered (1, 2, 3...)");
            modeBox.Items.Add("Typed headings");
            modeBox.Items.Add("Stored in the BIN");
        }

        modeBox.SelectedIndex = (int)axis.Mode;
        this.FillBits(bitsBox, axis.Bits);
        this.FindControl<TextBox>(modeBox.Name == "XModeBox" ? "XUnitsBox" : "YUnitsBox")!.Text = axis.Units;
        this.FindControl<TextBox>(modeBox.Name == "XModeBox" ? "XLabelsBox" : "YLabelsBox")!.Text = axis.Labels;
        this.FindControl<TextBox>(modeBox.Name == "XModeBox" ? "XAddressBox" : "YAddressBox")!.Text = axis.Address;
        this.FindControl<TextBox>(modeBox.Name == "XModeBox" ? "XEquationBox" : "YEquationBox")!.Text = axis.Equation;
        this.FindControl<TextBox>(modeBox.Name == "XModeBox" ? "XDecimalsBox" : "YDecimalsBox")!.Text = axis.Decimals;
    }

    /// <summary>The typed boxes back into the draft.</summary>
    private void ReadDraft()
    {
        this.draft.Name = this.FindControl<TextBox>("NameBox")!.Text ?? string.Empty;
        this.draft.Category = this.FindControl<TextBox>("CategoryBox")!.Text ?? string.Empty;
        this.draft.SubCategory = this.FindControl<TextBox>("SubCategoryBox")!.Text ?? string.Empty;
        this.draft.Description = this.FindControl<TextBox>("DescriptionBox")!.Text ?? string.Empty;
        this.draft.Address = this.FindControl<TextBox>("AddressBox")!.Text ?? string.Empty;
        this.draft.Rows = this.FindControl<TextBox>("RowsBox")!.Text ?? string.Empty;
        this.draft.Columns = this.FindControl<TextBox>("ColumnsBox")!.Text ?? string.Empty;
        this.draft.Units = this.FindControl<TextBox>("UnitsBox")!.Text ?? string.Empty;
        this.draft.Decimals = this.FindControl<TextBox>("DecimalsBox")!.Text ?? string.Empty;
        this.draft.Equation = this.FindControl<TextBox>("EquationBox")!.Text ?? string.Empty;
        this.draft.Mask = this.FindControl<TextBox>("MaskBox")!.Text ?? string.Empty;
        this.draft.IsSigned = this.FindControl<CheckBox>("IsSignedBox")!.IsChecked == true;
        this.draft.IsLittleEndian = this.FindControl<CheckBox>("IsLittleEndianBox")!.IsChecked == true;
        this.draft.ElementBits = this.BitsOf(this.FindControl<ComboBox>("ElementBitsBox")!, 16);
        this.ReadAxis(this.FindControl<ComboBox>("XModeBox")!, this.FindControl<ComboBox>("XBitsBox")!,
            this.FindControl<TextBox>("XUnitsBox")!, this.FindControl<TextBox>("XLabelsBox")!,
            this.FindControl<TextBox>("XAddressBox")!, this.FindControl<TextBox>("XEquationBox")!,
            this.FindControl<TextBox>("XDecimalsBox")!, this.draft.X);
        this.ReadAxis(this.FindControl<ComboBox>("YModeBox")!, this.FindControl<ComboBox>("YBitsBox")!,
            this.FindControl<TextBox>("YUnitsBox")!, this.FindControl<TextBox>("YLabelsBox")!,
            this.FindControl<TextBox>("YAddressBox")!, this.FindControl<TextBox>("YEquationBox")!,
            this.FindControl<TextBox>("YDecimalsBox")!, this.draft.Y);
    }

    private void ReadAxis(ComboBox modeBox, ComboBox bitsBox, TextBox units, TextBox labels, TextBox address, TextBox equation, TextBox decimals, AxisDraft axis)
    {
        axis.Mode = modeBox.SelectedIndex is { } mode && mode >= 0 ? (AxisMode)mode : AxisMode.Numbers;
        axis.Bits = this.BitsOf(bitsBox, 16);
        axis.Units = units.Text ?? string.Empty;
        axis.Labels = labels.Text ?? string.Empty;
        axis.Address = address.Text ?? string.Empty;
        axis.Equation = equation.Text ?? string.Empty;
        axis.Decimals = decimals.Text ?? string.Empty;
    }

    private int BitsOf(ComboBox box, int fallback)
    {
        object? chosen = box.SelectedItem;
        return chosen is int bits ? bits : fallback;
    }

    /// <summary>The other tables in the session's definition, so the draft can catch a repeated name and an overlap.</summary>
    private List<TableDefinition> OtherTables()
    {
        List<TableDefinition> tables = new();
        this.Walk(this.viewModel.Categories, tables);
        return tables;
    }

    private void Walk(System.Collections.ObjectModel.ObservableCollection<ParameterNode> nodes, List<TableDefinition> tables)
    {
        foreach (ParameterNode node in nodes)
        {
            if (node.Table != null)
            {
                tables.Add(node.Table);
            }

            this.Walk(node.Children, tables);
        }
    }

    /// <summary>Check and apply. False (with the problems listed on the window) when the form needs fixing first.</summary>
    internal bool TryApply()
    {
        this.ReadDraft();
        bool ok = this.draft.TryBuild(this.viewModel.BinData ?? Array.Empty<byte>(), this.OtherTables(),
            out TableDefinition? table, out List<string> errors, out List<string> warnings);

        ListBox problems = this.FindControl<ListBox>("Problems")!;
        TextBlock outcome = this.FindControl<TextBlock>("Outcome")!;
        problems.Items.Clear();
        foreach (string error in errors)
        {
            problems.Items.Add(new ListBoxItem
            {
                Content = error,
                Foreground = new SolidColorBrush(Avalonia.Media.Color.Parse("#E8A838")),
            });
        }

        if (!ok)
        {
            outcome.Text = "Fix the problems above and apply again. Nothing has been changed.";
            return false;
        }

        foreach (string warning in warnings)
        {
            problems.Items.Add(new ListBoxItem { Content = warning, Opacity = 0.85 });
        }

        this.viewModel.ApplyDefinition(this.draft.Original, table!);
        outcome.Text = warnings.Count > 0
            ? "Applied, with the warnings above. Use Save as my definition to keep it."
            : "Applied. Use Save as my definition to keep it (the XDF you opened is not changed).";
        return true;
    }

    private void OnApply(object? sender, RoutedEventArgs e)
    {
        if (this.TryApply())
        {
            this.Close();
        }
    }

    private void OnClose(object? sender, RoutedEventArgs e) => this.Close();
}
