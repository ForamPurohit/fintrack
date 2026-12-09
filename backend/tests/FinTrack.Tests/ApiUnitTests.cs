using FinTrack.Api.Endpoints;
using FinTrack.Infrastructure.Domain;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Xunit;

namespace FinTrack.Tests;

public class ValidationFilterTests
{
    private static readonly object Passed = new();

    private static ValueTask<object?> Run(object request)
    {
        var ctx = new DefaultEndpointFilterInvocationContext(new DefaultHttpContext(), request);
        return new ValidationFilter<CreateInvoiceRequest>().InvokeAsync(ctx, _ => ValueTask.FromResult<object?>(Passed));
    }

    [Fact]
    public async Task Valid_request_reaches_the_endpoint()
    {
        var result = await Run(new CreateInvoiceRequest("INV-1", "Vendor", Province.ON, 10m, new DateOnly(2026, 12, 1)));
        result.Should().BeSameAs(Passed);
    }

    [Fact]
    public async Task Invalid_request_returns_validation_problem_with_field_errors()
    {
        var result = await Run(new CreateInvoiceRequest("", new string('x', 300), Province.ON, 0m, new DateOnly(2026, 12, 1), "EUR"));

        var problem = result.Should().BeOfType<ProblemHttpResult>().Subject;
        problem.StatusCode.Should().Be(400);
        problem.ProblemDetails.Should().BeOfType<HttpValidationProblemDetails>()
            .Which.Errors.Keys.Should().BeEquivalentTo("InvoiceNumber", "VendorName", "Subtotal", "Currency");
    }

    [Fact]
    public async Task Missing_body_is_a_bad_request()
    {
        var ctx = new DefaultEndpointFilterInvocationContext(new DefaultHttpContext());
        var result = await new ValidationFilter<CreateInvoiceRequest>().InvokeAsync(ctx, _ => ValueTask.FromResult<object?>(Passed));
        result.Should().BeOfType<BadRequest>();
    }
}

public class DtoMappingTests
{
    [Fact]
    public void Invoice_dto_exposes_enums_as_text()
    {
        var dto = InvoiceDto.From(new Invoice { Id = Guid.NewGuid(), InvoiceNumber = "A", Province = Province.QC, Status = InvoiceStatus.Approved });
        dto.Province.Should().Be("QC");
        dto.Status.Should().Be("Approved");
    }

    [Fact]
    public void Payment_dto_carries_review_reason()
    {
        var dto = PaymentDto.From(new Payment { Id = Guid.NewGuid(), Status = PaymentStatus.NeedsReview, ReviewReason = "why" });
        dto.Status.Should().Be("NeedsReview");
        dto.ReviewReason.Should().Be("why");
    }
}
