namespace Resrcify.SharedKernel.Results.Primitives;

/// <summary>
/// The success case of a <see cref="Result"/>, which carries no value: <c>result switch { Success =&gt; ..., Failure f =&gt; ... }</c>.
/// </summary>
public readonly record struct Success;
