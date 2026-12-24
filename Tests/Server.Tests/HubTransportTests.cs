using System;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Remotely.Server.Hubs;

namespace Remotely.Server.Tests;

[TestClass]
public class HubTransportTests
{
    [TestMethod]
    public void SondageLong_FiniAvantLeDelaiDuProxy()
    {
        var options = new HttpConnectionDispatcherOptions();

        HubTransport.Configure(options);

        // nginx coupe une requête sans réponse au bout de 60 s ; marge pour le réseau.
        Assert.IsTrue(options.LongPolling.PollTimeout <= TimeSpan.FromSeconds(50));
    }
}
