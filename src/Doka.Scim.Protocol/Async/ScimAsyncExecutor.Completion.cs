namespace Doka.Scim.Protocol.Async;

internal sealed partial class ScimAsyncExecutor
{
    private sealed partial class Execution
    {
        /// <summary>
        ///     Records the error as the terminal result, but only while the original caller is still bound to the
        ///     operation in the same way as when the execution started. Returns false when the store refuses the result
        ///     because this attempt is no longer the current one.
        /// </summary>
        internal async Task<bool> RejectAsync(
            ScimProtocolException error,
            CancellationToken cancellationToken
        )
        {
            var restored = await _authority
                .RestoreAsync(_intent.Scope, cancellationToken)
                .ConfigureAwait(false);

            var active = restored is null
                ? null
                : await _authority
                    .ResolveAsync(restored, _intent.ResourceType, _intent.Method, _id, false, cancellationToken)
                    .ConfigureAwait(false);

            if (_denied != active is null)
            {
                return true;
            }

            active ??= await _authority
                .ConfirmExecutionDenialAsync(
                    _intent.Scope,
                    _intent.ResourceType,
                    _intent.Method,
                    _intent.SubjectId,
                    _intent.TransactionId,
                    cancellationToken)
                .ConfigureAwait(false);

            if (!HasExecutionBinding(active)
                || !ScimAsyncRequests.MatchesHistoricalGrant(_grant, active))
            {
                return true;
            }

            // WHY: A changed catalog leaves the operation to the host until its retry lifetime ends. After that the
            // failure is the result even though the catalog is still changed.
            if (!Expired
                && !await HoldsCatalogAsync(restored, active, cancellationToken)
                    .ConfigureAwait(false))
            {
                return true;
            }

            error = await FinalErrorAsync(error, cancellationToken)
                .ConfigureAwait(false);

            if (!await _store
                .FailAsync(
                    _worker.AttemptOf(_intent)
                        .State,
                    Failure(error),
                    _passed,
                    cancellationToken)
                .ConfigureAwait(false))
            {
                return false;
            }

            _worker.Settle(_intent);

            return true;
        }

        /// <summary>Checks that the operation still runs under the reference catalog it was accepted with.</summary>
        private async Task<bool> HoldsCatalogAsync(
            ClaimsPrincipal? restored,
            ScimAsyncGrant active,
            CancellationToken cancellationToken
        )
        {
            if (_catalogChecked)
            {
                return restored is not null
                    && await RestoreAccessAsync(restored, active, Data, cancellationToken)
                        .ConfigureAwait(false) is not null;
            }

            var binding = await ScimAsyncReferenceCatalog
                .ResolveAsync(
                    _services,
                    _worker._host.MountedCatalogs,
                    restored,
                    active.Scope,
                    active,
                    Data,
                    _intent,
                    cancellationToken)
                .ConfigureAwait(false);

            return binding.Matches;
        }

        private ScimAsyncTerminal Failure(
            ScimProtocolException error
        )
        {
            var body = new JsonObject
            {
                [ScimAttributeNames.Schemas] = new JsonArray(ScimMessageUris.Error),
                [ScimMessageMembers.Status] = error.Status.ToString(CultureInfo.InvariantCulture),
                [ScimMessageMembers.Detail] = error.Message,
            };

            if (error.ScimType is not null)
            {
                body[ScimMessageMembers.ScimType] = error.ScimType;
            }

            return Result(error.Status, body, null, reason: error.ScimType);
        }

        /// <summary>
        ///     Signs the completion SET, prepares its feed publication and protects the result envelope as the terminal
        ///     state of the operation.
        /// </summary>
        private ScimAsyncTerminal Result(
            int status,
            JsonObject? document,
            string? tag,
            long? revision = null,
            string? reason = null
        )
        {
            var token = SignCompletion(status, document, tag);
            var original = new JsonWebToken(token);
            token = _grant.Encryption?.Encrypt(token) ?? token;
            var publication = _grant.CompletionFeed is { } feed
                ? Publication(feed, original, token)
                : null;

            var result = new ScimAsyncResult(
                token,
                _grant.DisclosureRevision,
                _grant.Issuer,
                _grant.Audience,
                status,
                document,
                tag,
                _location,
                ScimCompletionBinding.For(
                    _grant,
                    status < ScimHttpStatusCodes.BadRequest
                    && document is not null
                    && ScimNativeCredentialFields
                        .Present(_type, document)
                        .Any()))
            {
                CollectionKey = _collectionKey,
                ChannelId = Data.ChannelId,
            };

            var bytes = JsonSerializer.SerializeToUtf8Bytes(result);
            try
            {
                return new ScimAsyncTerminal(
                    ScimAsyncRequests
                        .Protector(_services, _intent.Scope, _intent.TransactionId, "result")
                        .Protect(bytes),
                    status,
                    revision,
                    reason,
                    publication) { CollectionKey = _collectionKey };
            }
            finally
            {
                CryptographicOperations.ZeroMemory(bytes);
            }
        }

        private string SignCompletion(
            int status,
            JsonObject? document,
            string? tag
        )
        {
            var subject = "/" + _type.Endpoint.Trim('/') + "/" + Uri.EscapeDataString(_intent.SubjectId);
            var events = ScimSecurityEvents.Completed(
                _intent.Method,
                status,
                status >= ScimHttpStatusCodes.BadRequest && _intent.Method == ScimHttpMethods.Post
                    ? null
                    : _location,
                status >= ScimHttpStatusCodes.BadRequest || _includeBody
                    ? document
                    : null,
                tag,
                Data.Part?.BulkId);

            return ScimSetCodec.Sign(
                _grant.Issuer,
                _grant.Audience,
                _intent.TransactionId,
                subject,
                events,
                _worker._clock.GetUtcNow(),
                null,
                _grant.SigningCredentials,
                _denied
                || _resultScope is null
                || (_intent.Method == ScimHttpMethods.Post && status >= ScimHttpStatusCodes.BadRequest)
                    ? null
                    : ScimOutboundIdentifiers.Bind(_grant.SubjectPolicy, _type, _resultScope));
        }

        private ScimPreparedPublication Publication(
            ScimSetFeed feed,
            JsonWebToken original,
            string token
        )
        {
            if (feed.Scope.SourceId != _intent.Scope.SourceId
                || feed.Scope.TenantId != _intent.Scope.TenantId
                || feed.Issuer != _grant.Issuer
                || feed.Audience != _grant.Audience)
            {
                throw new InvalidOperationException("The completion feed does not match the authorized operation.");
            }

            var protection = _services.GetRequiredService<IDataProtectionProvider>();
            var protectedSet = ScimSetProtection
                .Protector(protection, feed, false, original.Id)
                .Protect(Encoding.ASCII.GetBytes(token));

            var digest = Convert.ToHexString(SHA256.HashData(Base64UrlEncoder.DecodeBytes(original.EncodedPayload)));

            return new ScimPreparedPublication(
                feed,
                original.Id,
                protectedSet,
                digest,
                null,
                [],
                _grant.DisclosureRevision,
                token.Length);
        }
    }
}
