using System.Globalization;
using System.Net;
using System.Text;

using DiskDoctor.Domain.Common;
using DiskDoctor.Domain.Snapshots;
using DiskDoctor.Domain.Suggestions;

namespace DiskDoctor.Domain.Reporting;

public sealed record ReportInput(
    DateTime GeneratedUtc,
    string AppVersion,
    IReadOnlyList<DriveSample> Drives,
    SnapshotHeader? Snapshot,
    IReadOnlyList<FolderSize> TopFolders,
    IReadOnlyList<LargeFileRecord> LargeFiles,
    SnapshotComparison? Comparison,
    IReadOnlyList<Suggestion> Suggestions);

/// <summary>Builds self-contained TXT and HTML reports (US-9.1). All dynamic text is HTML-encoded (threat T4).</summary>
public static class ReportBuilder
{
    private static readonly CultureInfo Pt = CultureInfo.InvariantCulture;

    public static string BuildText(ReportInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var sb = new StringBuilder();
        sb.AppendLine("DiskDoctor — Relatório");
        sb.AppendLine(Pt, $"Gerado: {input.GeneratedUtc.ToLocalTime():yyyy-MM-dd HH:mm} · versão {input.AppVersion}");
        sb.AppendLine();
        sb.AppendLine("== Discos ==");
        foreach (var d in input.Drives)
        {
            var warn = d.FreeFraction < 0.10 ? "  [POUCO ESPAÇO]" : string.Empty;
            sb.AppendLine(Pt, $"{d.Drive,-4} total {ByteFormatter.Format(d.TotalBytes),10}  livre {ByteFormatter.Format(d.FreeBytes),10}  ({ByteFormatter.FormatPercent(d.FreeFraction)}){warn}");
        }

        if (input.Snapshot is { } s)
        {
            sb.AppendLine();
            sb.AppendLine(Pt, $"== Análise de {s.Root} ({s.FinishedUtc.ToLocalTime():yyyy-MM-dd HH:mm}) ==");
            sb.AppendLine(Pt, $"Tamanho aparente {ByteFormatter.Format(s.ApparentBytes)} · recuperável real {ByteFormatter.Format(s.ReclaimableBytes)} · {ByteFormatter.FormatCount(s.FileCount)} ficheiros");
            foreach (var f in input.TopFolders)
            {
                sb.AppendLine(Pt, $"  {ByteFormatter.Format(f.ApparentBytes),10}  {f.Path}");
            }
        }

        if (input.LargeFiles.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("== Ficheiros grandes ==");
            foreach (var f in input.LargeFiles)
            {
                sb.AppendLine(Pt, $"  {ByteFormatter.Format(f.SizeBytes),10}  {f.ModifiedUtc.ToLocalTime():yyyy-MM-dd}  {f.Path}");
            }
        }

        if (input.Comparison is { } c)
        {
            sb.AppendLine();
            sb.AppendLine(Pt, $"== Crescimento (total {ByteFormatter.FormatSigned(c.TotalDeltaBytes)}) ==");
            foreach (var d in c.TopChanges)
            {
                sb.AppendLine(Pt, $"  {ByteFormatter.FormatSigned(d.DeltaBytes),11}  {d.Path}{KindSuffix(d.Kind)}");
            }
        }

        if (input.Suggestions.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("== Recomendações ==");
            foreach (var r in input.Suggestions)
            {
                sb.AppendLine(Pt, $"- [{Label(r.Rule.Classification)}] {r.Rule.Name}: {ByteFormatter.Format(r.EstimatedApparentBytes)} (recuperável ≈ {ByteFormatter.Format(r.EstimatedReclaimableBytes)})");
                sb.AppendLine(Pt, $"  {r.Rule.Explanation}");
                if (r.Advice is { } advice)
                {
                    sb.AppendLine(Pt, $"  Sugestão: {advice}");
                }
            }
        }

        return sb.ToString();
    }

    public static string BuildHtml(ReportInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        static string E(string? s) => WebUtility.HtmlEncode(s ?? string.Empty);
        var sb = new StringBuilder();
        sb.Append("""
            <!DOCTYPE html>
            <html lang="pt-PT"><head><meta charset="utf-8">
            <meta http-equiv="Content-Security-Policy" content="default-src 'none'; style-src 'unsafe-inline'">
            <title>DiskDoctor — Relatório</title>
            <style>
            body{font:14px/1.5 "Segoe UI",system-ui,sans-serif;color:#1D1C1A;background:#F4F3F1;margin:0;padding:32px}
            main{max-width:1040px;margin:0 auto;background:#fff;border:1px solid #E2DFDA;border-radius:4px;padding:32px}
            h1{font-size:22px;margin:0 0 4px}h2{font-size:15px;margin:28px 0 8px;border-bottom:1px solid #E2DFDA;padding-bottom:6px}
            .meta{color:#5C5852}table{border-collapse:collapse;width:100%}td,th{padding:5px 8px;border-bottom:1px solid #EEECE8;text-align:left;vertical-align:top}
            th{color:#5C5852;font-weight:600}.n{text-align:right;font-variant-numeric:tabular-nums;white-space:nowrap}
            .warn{color:#A3372A;font-weight:600}.tag{font-size:12px;font-weight:600;padding:1px 6px;border:1px solid currentColor;border-radius:3px}
            .safe{color:#2E6B47}.review{color:#8A5A0B}.protected{color:#4F5A63}.path{word-break:break-all}
            </style></head><body><main>
            """);
        sb.Append(Pt, $"<h1>DiskDoctor — Relatório</h1><p class=\"meta\">Gerado em {E(input.GeneratedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm", Pt))} · versão {E(input.AppVersion)}</p>");

        sb.Append("<h2>Discos</h2><table><tr><th>Unidade</th><th class=\"n\">Total</th><th class=\"n\">Livre</th><th class=\"n\">% livre</th><th>Estado</th></tr>");
        foreach (var d in input.Drives)
        {
            var state = d.FreeFraction < 0.10 ? "<span class=\"warn\">Pouco espaço</span>" : "OK";
            sb.Append(Pt, $"<tr><td>{E(d.Drive)}</td><td class=\"n\">{E(ByteFormatter.Format(d.TotalBytes))}</td><td class=\"n\">{E(ByteFormatter.Format(d.FreeBytes))}</td><td class=\"n\">{E(ByteFormatter.FormatPercent(d.FreeFraction))}</td><td>{state}</td></tr>");
        }

        sb.Append("</table>");

        if (input.Snapshot is { } s)
        {
            sb.Append(Pt, $"<h2>Análise de {E(s.Root)}</h2><p>Tamanho aparente <b>{E(ByteFormatter.Format(s.ApparentBytes))}</b> · recuperável real <b>{E(ByteFormatter.Format(s.ReclaimableBytes))}</b> · {E(ByteFormatter.FormatCount(s.FileCount))} ficheiros</p>");
            sb.Append("<table><tr><th>Pasta</th><th class=\"n\">Tamanho</th></tr>");
            foreach (var f in input.TopFolders)
            {
                sb.Append(Pt, $"<tr><td class=\"path\">{E(f.Path)}</td><td class=\"n\">{E(ByteFormatter.Format(f.ApparentBytes))}</td></tr>");
            }

            sb.Append("</table>");
        }

        if (input.LargeFiles.Count > 0)
        {
            sb.Append("<h2>Ficheiros grandes</h2><table><tr><th>Ficheiro</th><th class=\"n\">Tamanho</th><th>Modificado</th></tr>");
            foreach (var f in input.LargeFiles)
            {
                sb.Append(Pt, $"<tr><td class=\"path\">{E(f.Path)}</td><td class=\"n\">{E(ByteFormatter.Format(f.SizeBytes))}</td><td>{E(f.ModifiedUtc.ToLocalTime().ToString("yyyy-MM-dd", Pt))}</td></tr>");
            }

            sb.Append("</table>");
        }

        if (input.Comparison is { } c)
        {
            sb.Append(Pt, $"<h2>Crescimento (total {E(ByteFormatter.FormatSigned(c.TotalDeltaBytes))})</h2><table><tr><th>Pasta</th><th class=\"n\">Δ</th></tr>");
            foreach (var d in c.TopChanges)
            {
                sb.Append(Pt, $"<tr><td class=\"path\">{E(d.Path)}{E(KindSuffix(d.Kind))}</td><td class=\"n\">{E(ByteFormatter.FormatSigned(d.DeltaBytes))}</td></tr>");
            }

            sb.Append("</table>");
        }

        if (input.Suggestions.Count > 0)
        {
            sb.Append("<h2>Recomendações</h2><table><tr><th>Classe</th><th>Categoria</th><th class=\"n\">Estimativa</th><th>Porquê</th></tr>");
            foreach (var r in input.Suggestions)
            {
                var css = r.Rule.Classification.ToString().ToLowerInvariant();
                var advice = r.Advice is null ? string.Empty : $"<br><i>{E(r.Advice)}</i>";
                sb.Append(Pt, $"<tr><td><span class=\"tag {css}\">{E(Label(r.Rule.Classification))}</span></td><td>{E(r.Rule.Name)}</td><td class=\"n\">{E(ByteFormatter.Format(r.EstimatedApparentBytes))}</td><td>{E(r.Rule.Explanation)}{advice}</td></tr>");
            }

            sb.Append("</table>");
        }

        sb.Append("</main></body></html>");
        return sb.ToString();
    }

    private static string KindSuffix(ChangeKind kind) => kind switch
    {
        ChangeKind.New => " (nova)",
        ChangeKind.Removed => " (removida)",
        _ => string.Empty,
    };

    private static string Label(Rules.Classification c) => c switch
    {
        Rules.Classification.Safe => "SEGURO",
        Rules.Classification.Review => "REVER",
        _ => "PROTEGIDO",
    };
}
