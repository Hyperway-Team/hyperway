using System;
using NUnit.Framework;

namespace Hyperway.Tests
{
    public class FailureProbe
    {
        [Test]
        public void IntentionalFailure()
        {
            if (Environment.GetEnvironmentVariable("HYPERWAY_FAILURE_PROBE") != "1")
                Assert.Ignore("Run scripts/engine.py failure-probe to verify failure detection.");
            Assert.Fail("Intentional M0 failure reporting probe.");
        }
    }
}
