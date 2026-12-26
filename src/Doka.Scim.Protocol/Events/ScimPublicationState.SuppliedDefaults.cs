namespace Doka.Scim.Protocol.Events;

public sealed partial class ScimPublicationState
{
    private sealed partial class Publication
    {
        /// <summary>
        ///     Adds the Bluetooth address mode the provider stored by default to the operations and to their replayed
        ///     result, as far as the recipient may see it.
        /// </summary>
        /// <remarks>
        ///     WHY: <c>isRandom</c> defaults to false and is the only default the provider stores. It is writable, so a
        ///     PATCH can carry it. The replay shows whether the operations leave it out, also after a removal.
        ///     https://www.rfc-editor.org/rfc/rfc9944.html#section-7.1.1
        /// </remarks>
        private void SupplyAddressMode(
            JsonObject replayed,
            JsonObject visible,
            JsonArray operations
        )
        {
            if (_change.Type.BaseSchema.Id != ScimSchemaUris.Device
                || replayed[ScimSchemaUris.Ble] is not JsonObject extension
                || extension.ContainsKey(ScimAttributeNames.IsRandom)
                || visible[ScimSchemaUris.Ble]?[ScimAttributeNames.IsRandom] is not { } mode)
            {
                return;
            }

            extension[ScimAttributeNames.IsRandom] = mode.DeepClone();
            operations.Add(
                new JsonObject
                {
                    [ScimMessageMembers.Op] = ScimPatchOperations.Add,
                    [ScimMessageMembers.Path] = ScimSchemaUris.Ble + ":" + ScimAttributeNames.IsRandom,
                    [ScimMessageMembers.Value] = mode.DeepClone(),
                });
        }
    }
}
