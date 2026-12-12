using UniFFISharp.Generator.Arbitration;
using UniFFISharp.Generator.Codegen;
using Xunit;

namespace UniFFISharp.Tests;

public class CallbackDispatchTests
{
    [Fact]
    public void EachMatchingCandidateAppearsOnceInDeclarationOrder()
    {
        CallbackImplementationInfo[] candidates =
        [
            new("global::Demo.Last", "Last", false, ["IObserver", "Demo.IObserver"]),
            new("global::Demo.Other", "Other", true, ["INewObserver", "Demo.XIObserver", "Demo.IOBSERVER"]),
            new("global::Demo.First", "First", true, ["global::Demo.IObserver"])
        ];

        Assert.Equal(new[] { "global::Demo.Last", "global::Demo.First" },
            CallbackDispatch.Implementations(candidates, "IObserver"));
        Assert.Empty(CallbackDispatch.Implementations(candidates, "IEmpty"));
        Assert.Empty(CallbackDispatch.Implementations(null, "IObserver"));
    }
}
