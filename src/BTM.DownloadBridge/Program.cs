using BTM.DownloadBridge;

// The ordinary build never accepts browser invocations.
return args is ["--lab"] ? await BridgeTransport.Run(TimeSpan.FromMinutes(30)) : 2;
