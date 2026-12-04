namespace Resrcify.SharedKernel.Abstractions.Modules;

/// <summary>
/// How a module's work is marked in telemetry, in an app hosting modules: the packages tag what a module's types do
/// (the mediator's requests, the message bus' consumers) with the module's name.
/// </summary>
public static class ModuleTelemetry
{
    /// <summary>The tag on spans and metrics (<c>module</c>): <c>mediator.request.duration</c> and the request's span.</summary>
    public const string Tag = "module";

    /// <summary>The property on log lines (<c>Module</c>), from a logging scope around the module's work.</summary>
    public const string LogProperty = "Module";
}
