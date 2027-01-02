using Xunit;
using Xunit.Abstractions;
using Xunit.Sdk;

namespace Umpk.IntegrationTests;

/// <summary>A nightly theory over (version, protocol, action) rows of <see cref="MenuActionsLiveTests"/>. An action that a release does not have becomes a skipped test that names the reason.</summary>
[AttributeUsage(AttributeTargets.Method)]
[XunitTestCaseDiscoverer("Umpk.IntegrationTests.MenuActionDiscoverer", "Umpk.IntegrationTests")]
public sealed class MenuActionTheoryAttribute : TheoryAttribute
{
    /// <summary>Creates the attribute, skipping the whole theory when nightly is disabled.</summary>
    public MenuActionTheoryAttribute()
    {
        if (!IntegrationConfig.NightlyEnabled)
            Skip = "Nightly-only live-server test. Set UMPK_NIGHTLY=1 to run.";

    }
}

/// <summary>Turns the rows that <see cref="MenuActionsLiveTests.SkipReason"/> names into skipped test cases.</summary>
public sealed class MenuActionDiscoverer(IMessageSink diagnostics) : TheoryDiscoverer(diagnostics)
{
    /// <inheritdoc />
    protected override IEnumerable<IXunitTestCase> CreateTestCasesForDataRow(
        ITestFrameworkDiscoveryOptions discoveryOptions, ITestMethod testMethod, IAttributeInfo theoryAttribute, object[] dataRow) =>
        MenuActionsLiveTests.SkipReason((int)dataRow[1], (string)dataRow[2]) is { } reason
            ? CreateTestCasesForSkippedDataRow(discoveryOptions, testMethod, theoryAttribute, dataRow, reason)
            : base.CreateTestCasesForDataRow(discoveryOptions, testMethod, theoryAttribute, dataRow);
}

/// <summary>Runs the releases one after the other, each with its actions in their listed order.</summary>
public sealed class MenuActionOrderer : ITestCaseOrderer
{
    /// <inheritdoc />
    public IEnumerable<TTestCase> OrderTestCases<TTestCase>(IEnumerable<TTestCase> testCases)
        where TTestCase : ITestCase =>
        testCases.OrderBy(static test => test.TestMethodArguments is [_, int protocol, string action] ? MenuActionsLiveTests.Order(protocol, action) : 0);
}
