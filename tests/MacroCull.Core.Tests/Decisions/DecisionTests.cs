using MacroCull.Core.Decisions;

namespace MacroCull.Core.Tests.Decisions;

[TestClass]
public class DecisionTests
{
    [TestMethod]
    [DataRow(3, 3)]
    [DataRow(0, 0)]
    [DataRow(7, 5)]
    [DataRow(-2, 0)]
    public void StarCount_Keep_ClampedToZeroToFive(int stars, int expected)
    {
        Assert.AreEqual(new Decision(Pick.Keep, expected), Decision.Keep(stars));
    }

    [TestMethod]
    public void Nothing_Reject_RejectWithoutStars()
    {
        Assert.AreEqual(new Decision(Pick.Reject, 0), Decision.Reject());
    }

    [TestMethod]
    public void DefaultDecision_ComparedWithNone_Equal()
    {
        Assert.AreEqual(Decision.None, default(Decision));
        Assert.AreNotEqual(Decision.None, Decision.Keep());
    }
}
