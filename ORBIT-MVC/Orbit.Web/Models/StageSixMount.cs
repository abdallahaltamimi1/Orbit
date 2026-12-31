namespace Orbit.Web.Models;

/// <summary>One stage-six component on a page. <paramref name="App"/> is the script /shared/stage-six/{App}.js that connects it to the server;
/// <paramref name="Data"/> is what that script needs to know about the page. Nothing in it grants access: the server checks every request again.</summary>
public sealed record StageSixMount(string App, object Data);
