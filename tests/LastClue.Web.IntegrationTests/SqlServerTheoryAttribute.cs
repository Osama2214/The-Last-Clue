using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace LastClue.Web.IntegrationTests;

/// <summary>A theory that is skipped when the disposable SQL Server connection is not set.</summary>
public sealed class SqlServerTheoryAttribute : TheoryAttribute
{
    public SqlServerTheoryAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(SqlServerFactAttribute.ConnectionVariable)))
            Skip = $"Set {SqlServerFactAttribute.ConnectionVariable} to run this test.";
    }
}
