namespace Doka.Scim.Protocol.Async;

/// <summary>The shape of the answer to one retrieval of an asynchronous result.</summary>
internal enum ScimAsyncResultAnswer
{
    /// <summary>
    ///     The retrieval used another method than GET or HEAD; the channel answers with the allowed methods.
    /// </summary>
    Method,

    /// <summary>The operation has not completed.</summary>
    Pending,

    /// <summary>The selected completion or Bulk directory.</summary>
    Selected,
}
