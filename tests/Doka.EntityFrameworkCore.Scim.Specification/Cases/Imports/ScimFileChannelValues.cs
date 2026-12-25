namespace Doka.EntityFrameworkCore.Scim.Specification;

// WHY: A static field of the generic ScimFileChannelSpecification would exist once per server type; the cases share
// one instance of each value.
internal static class ScimFileChannelValues
{
    internal static readonly ScimDeliveryProfile Delivery = new(
        "tenant",
        "inventory",
        "app",
        "file-accounts",
        1,
        ScimFileLab.UserType,
        [new ScimFilterPath(null, "userName", null), new ScimFilterPath(null, "active", null)]);

    internal static readonly ScimDeliveryProfile AccountDelivery = new(
        "tenant",
        "inventory",
        "app",
        "profile",
        1,
        ScimFileLab.UserType,
        [new ScimFilterPath(null, "userName", null)]);
}
