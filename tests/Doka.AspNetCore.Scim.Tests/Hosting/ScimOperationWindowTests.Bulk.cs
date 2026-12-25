namespace Doka.AspNetCore.Scim.Tests.Hosting;

public sealed partial class ScimOperationWindowTests
{
    [Fact]
    public async Task PostBulk_PlanningOutlastsTheBudget_Returns503WithTheGrantedMethods()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.StartAsync(cancellationToken);
        fixture.JumpBeforeValidation(s_beyond);
        const string bulk = $$$"""{"schemas":["{{{BulkSchema}}}"],"Operations":["""
            + $$$"""{"method":"POST","path":"/Users","bulkId":"a","data":{"schemas":"""
            + $$$"""["{{{UserSchema}}}"],"userName":"changed"}}]}""";

        // Act
        using var response = await fixture.Host.SendAsync(HttpMethod.Post, "/Bulk", cancellationToken, bulk);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);

        // Assert
        AssertExhausted((int)response.StatusCode, body);
        Assert.Equal("OPTIONS,POST", string.Join(',', response.Content.Headers.Allow.Order(StringComparer.Ordinal)));
    }
}
