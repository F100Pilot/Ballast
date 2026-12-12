using DiskDoctor.Domain.Reporting;

namespace DiskDoctor.Domain.Tests.Reporting;

public sealed class CsvWriterTests
{
    private static string One(CsvField field) => CsvWriter.Write(["h"], [[field]]).Split("\r\n")[1];

    [Fact]
    public void Writes_header_and_rows_with_semicolons_and_crlf()
    {
        var csv = CsvWriter.Write(["A", "B"], [[CsvField.Text("x"), CsvField.Number(5)]]);

        Assert.Equal("A;B\r\nx;5\r\n", csv);
    }

    [Theory]
    [InlineData("a;b", "\"a;b\"")]
    [InlineData("say \"hi\"", "\"say \"\"hi\"\"\"")]
    [InlineData("l1\nl2", "\"l1\nl2\"")]
    [InlineData("l1\r\nl2", "\"l1\r\nl2\"")]
    [InlineData("plain, with comma", "plain, with comma")]
    public void Quotes_fields_that_need_it(string input, string expected) =>
        Assert.Equal(expected, CsvWriter.Write(["h"], [[CsvField.Text(input)]]).Substring(3, expected.Length));

    [Theory]
    [InlineData("=SUM(A1)", "'=SUM(A1)")]
    [InlineData("+1", "'+1")]
    [InlineData("-1", "'-1")]
    [InlineData("@cmd", "'@cmd")]
    [InlineData("\tx", "'\tx")]
    public void Guards_against_formula_injection(string input, string expected) =>
        Assert.Equal(expected, One(CsvField.Text(input)));

    [Fact]
    public void Injection_prefix_is_combined_with_quoting() =>
        Assert.Equal("\"'=1;2\"", One(CsvField.Text("=1;2")));

    [Fact]
    public void Numbers_are_raw_even_when_negative() =>
        Assert.Equal("-1234", One(CsvField.Number(-1234)));

    [Fact]
    public void Null_and_empty_text_are_empty_cells() =>
        Assert.Equal(string.Empty, One(CsvField.Text(null)));

    [Fact]
    public void Bytes_start_with_utf8_bom_and_keep_accents()
    {
        var bytes = CsvWriter.ToBytes("ção\r\n");

        Assert.Equal([0xEF, 0xBB, 0xBF], bytes[..3]);
        Assert.Equal("ção\r\n", System.Text.Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3));
    }
}
