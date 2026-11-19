using System.Diagnostics.CodeAnalysis;

namespace Jmac.SharedKernel.Results;

/// <summary>Outcome of an operation that either produces a value or fails with an expected <see cref="Error"/>.</summary>
public readonly struct Result<T>
{
    private readonly T? _value;

    private Result(T value)
    {
        _value = value;
        Error = null;
    }

    private Result(Error error)
    {
        _value = default;
        Error = error;
    }

    public Error? Error { get; }

    [MemberNotNullWhen(false, nameof(Error))]
    public bool IsSuccess => Error is null;

    public T Value => IsSuccess ? _value! : throw new InvalidOperationException($"Result failed with {Error.Code}.");

#pragma warning disable CA1000 // Factory members on the generic result type are the idiomatic API.
    public static Result<T> Success(T value) => new(value);

    public static Result<T> Failure(Error error) => new(error);
#pragma warning restore CA1000

#pragma warning disable CA2225 // Implicit conversions are the intended way to build results.
    public static implicit operator Result<T>(T value) => new(value);

    public static implicit operator Result<T>(Error error) => new(error);
#pragma warning restore CA2225
}
