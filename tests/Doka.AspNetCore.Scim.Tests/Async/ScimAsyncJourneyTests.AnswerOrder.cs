using Doka.AspNetCore.Scim.Tests.Admission;

namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    private const string MalformedResult = "AsyncResults/NOT-A-TRANSACTION";

    [Fact]
    public async Task DeleteAsyncResult_MalformedTransaction_Returns405BeforeCheckingTheAddress()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var response = await SendAsync(HttpMethod.Delete, MalformedResult, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
    }

    [Fact]
    public async Task GetAsyncResult_MalformedTransactionWhileTheCoordinatorFails_Returns404WithoutAdmission()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (coordinator, _) = await RestartWithFailingAdmissionAsync(cancellationToken);
        coordinator.Fail(() => ScimFailingAdmission.Failure(ScimFailingAdmission.NotDatabase));

        // Act
        using var response = await SendAsync(HttpMethod.Get, MalformedResult, cancellationToken);
        coordinator.Recover();

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task GetAsyncResult_MalformedConditionOnAnUnknownTransaction_Returns404BeforeTheCondition()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            new Uri("AsyncResults/0123456789abcdef0123456789abcdef", UriKind.Relative));

        request.Headers.Add("X-Actor", "original");
        request.Headers.TryAddWithoutValidation("If-Match", "\"unterminated");

        // Act
        using var response = await Client.SendAsync(request, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task PostBulk_WaitedWithinTheReadDeadline_AnswersWithTheGrantedMethods()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartWithSerialBulkWaitAsync(false, cancellationToken);

        // Act
        using var response = await SendAsync(
            HttpMethod.Post,
            "Bulk",
            new AsyncSend(WaitBudgetBulk)
            {
                Async = true,
                Wait = 5,
            },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("OPTIONS,POST", string.Join(',', response.Content.Headers.Allow.Order(StringComparer.Ordinal)));
    }
}
