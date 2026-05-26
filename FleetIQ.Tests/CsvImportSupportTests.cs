using FleetIQ.Services;

namespace FleetIQ.Tests;

public class CsvImportSupportTests
{
    [Fact]
    public void ParseCsvLine_HandlesQuotedCommaAndEscapedQuote()
    {
        var values = CsvImportSupport.ParseCsvLine("\"2020 Tesla, Inc\",Model 3,\"He said \"\"hello\"\"\"");

        Assert.Equal(3, values.Count);
        Assert.Equal("2020 Tesla, Inc", values[0]);
        Assert.Equal("Model 3", values[1]);
        Assert.Equal("He said \"hello\"", values[2]);
    }
}
