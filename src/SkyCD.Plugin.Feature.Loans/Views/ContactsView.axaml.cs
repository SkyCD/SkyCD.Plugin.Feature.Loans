using System;
using System.Collections.Generic;
using System.IO;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using SkyCD.Plugin.Feature.Loans.Models;
using SkyCD.UI.Dialogs;
using SkyCD.UI.Localization;

namespace SkyCD.Plugin.Feature.Loans.Views;

public partial class ContactsView : UserControl
{
    private static FilePickerFileType VCardFileType => new(LoansKeys.Text.Get(LoansKeys.VCardFiles))
    {
        Patterns = ["*.vcf", "*.vcard"],
        MimeTypes = ["text/vcard", "text/x-vcard"]
    };

    private void OnContactNameLostFocus(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (DataContext is ContactsDialogViewModel viewModel)
            viewModel.ValidateContactName();
    }

    public ContactsView() => InitializeComponent();

    private async void ImportClicked(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not ContactsDialogViewModel viewModel ||
            TopLevel.GetTopLevel(this) is not { } owner)
        {
            return;
        }

        var files = await ModalStoragePicker.OpenFileAsync(owner, new FilePickerOpenOptions
        {
            Title = LoansKeys.Text.Get(LoansKeys.ImportContacts),
            AllowMultiple = true,
            FileTypeFilter = [VCardFileType]
        });
        if (files.Count == 0)
        {
            return;
        }

        var texts = new List<string>();
        try
        {
            foreach (var file in files)
            {
                await using var stream = await file.OpenReadAsync();
                using var reader = new StreamReader(stream);
                texts.Add(await reader.ReadToEndAsync());
            }
        }
        catch (Exception exception)
        {
            viewModel.Error = LoansKeys.Text.Format(LoansKeys.ContactsImportFailed, LoansKeys.DescribeException(exception));
            return;
        }

        viewModel.Import(string.Join("\n", texts));
    }

    private async void ExportClicked(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not ContactsDialogViewModel viewModel ||
            TopLevel.GetTopLevel(this) is not { } owner)
        {
            return;
        }

        var file = await ModalStoragePicker.SaveFileAsync(owner, new FilePickerSaveOptions
        {
            Title = LoansKeys.Text.Get(LoansKeys.ExportContacts),
            SuggestedFileName = "contacts.vcf",
            DefaultExtension = "vcf",
            FileTypeChoices = [VCardFileType]
        });
        if (file is null)
        {
            return;
        }

        var text = viewModel.Export();
        if (text.Length == 0)
        {
            return;
        }

        try
        {
            await using var stream = await file.OpenWriteAsync();
            await using var writer = new StreamWriter(stream);
            await writer.WriteAsync(text);
        }
        catch (Exception exception)
        {
            viewModel.Error = LoansKeys.Text.Format(LoansKeys.ContactsExportFailed, LoansKeys.DescribeException(exception));
        }
    }
}
