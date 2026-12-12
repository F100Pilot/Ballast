using System.IO;
using System.Text;

using DiskDoctor.Domain.Reporting;

namespace DiskDoctor.App.Services;

/// <summary>Asks for a target path, writes a CSV file and reports the outcome as pt-PT status text.</summary>
public static class CsvExporter
{
    /// <summary>Default save dialog; replaceable in tests. Returns null when cancelled.</summary>
    public static string? ShowSaveDialog(string suggestedName)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Exportar CSV",
            Filter = "CSV (*.csv)|*.csv",
            DefaultExt = ".csv",
            FileName = suggestedName,
            AddExtension = true,
        };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    public static string SuggestedName(string prefix) =>
        $"{prefix}-{DateTime.Now.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)}.csv";

    /// <summary>Returns the status message, or null when the user cancelled the dialog.</summary>
    public static string? Export(Func<string, string?> picker, string suggestedName, IReadOnlyList<string> header, IEnumerable<IReadOnlyList<CsvField>> rows)
    {
        var path = picker(suggestedName);
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        try
        {
            var bytes = CsvWriter.ToBytes(CsvWriter.Write(header, rows));
            File.WriteAllBytes(path, bytes);
            return $"Exportado para {path}.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $"Não foi possível guardar o ficheiro: {ex.Message}";
        }
    }
}
