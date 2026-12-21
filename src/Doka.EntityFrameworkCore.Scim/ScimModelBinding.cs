namespace Doka.EntityFrameworkCore.Scim;

internal sealed record ScimModelBinding(string Prefix)
{
    internal string Table => Prefix + "ScimIdentityReservations";

    internal void Validate(
        IReadOnlyModel model
    )
    {
        ScimAccountModel.Validate(model, Prefix);
        ScimResumeModel.Validate(model, Prefix);
        ScimDeliveryModel.Validate(model, Prefix);
        ScimAsyncModel.Validate(model, Prefix);
        ScimCursorModel.Validate(model, Prefix);
        ScimIdempotencyModel.Validate(model, Prefix);
        ScimProvisioningModel.Validate(model, Prefix);
        var entity = model.FindEntityType(typeof(ScimIdentityReservation));
        if (entity?.GetScimTableName() != Table
            || entity.FindPrimaryKey()
                ?.Properties is not [{ Name: nameof(ScimIdentityReservation.ReservationKey) }])
        {
            throw new InvalidOperationException(
                "The supplied model is missing the configured SCIM identity reservation mapping.");
        }

        var key = entity.FindProperty(nameof(ScimIdentityReservation.ReservationKey));
        if (key?.ClrType != typeof(string)
            || key.GetMaxLength() != 64
            || key.ValueGenerated != ValueGenerated.Never
            || key.IsNullable
            || key.IsUnicode() != false
            || key.IsFixedLength() != true)
        {
            throw new InvalidOperationException("The supplied SCIM reservation key mapping is incompatible.");
        }
    }
}
