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
            new("global::Demo.Other", "Other", true, ["INewObserver", "Demo.XIObserver", "Demo.IOBSERVER", "Other.IObserver", "global::Other.IObserver"]),
            new("global::Demo.First", "First", true, ["global::Demo.IObserver"]),
            new("global::Demo.Last", "Last", false, ["Demo.IObserver"])
        ];

        var dispatch = new CallbackDispatch(candidates, "Demo");
        Assert.Equal(new[] { "global::Demo.Last", "global::Demo.First" },
            dispatch.Implementations("IObserver"));
        Assert.Empty(dispatch.Implementations("IEmpty"));
        Assert.Empty(new CallbackDispatch(null, "Demo").Implementations("IObserver"));
    }
}
