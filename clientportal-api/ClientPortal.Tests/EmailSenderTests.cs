using ClientPortal.Core.Abstractions;
using ClientPortal.Infrastructure;
using FluentAssertions;
using MassTransit;
using MassTransit.Testing;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Onepunch.Common.Lib.DTO;

namespace ClientPortal.Tests;

/// <summary>Mail leaves the portal as a message for Notification Service; these check what is published and what is refused first.</summary>
public class EmailSenderTests
{
    private static readonly EmailSettings Settings = new() { FromName = "Agency Billing", ReplyTo = "billing@agency.test" };

    private static ServiceProvider Provider(Action<EmailSettings>? configure = null)
    {
        var services = new ServiceCollection();
        services.AddMassTransitTestHarness();
        services.Configure<EmailSettings>(o =>
        {
            o.FromName = Settings.FromName;
            o.ReplyTo = Settings.ReplyTo;
            configure?.Invoke(o);
        });
        services.AddScoped<IEmailSender, NotificationEmailSender>();
        return services.BuildServiceProvider(true);
    }

    [Fact]
    public async Task A_message_is_published_for_notification_service_with_the_agency_as_sender_name_and_reply_address()
    {
        await using var provider = Provider();
        var harness = provider.GetRequiredService<ITestHarness>();
        await harness.Start();
        await using var scope = provider.CreateAsyncScope();

        await scope.ServiceProvider.GetRequiredService<IEmailSender>().SendAsync(" Ap@Client.test ", "Invoice INV-1", "<p>Hello</p>");

        (await harness.Published.Any<SendEmailRequested>()).Should().BeTrue();
        var sent = harness.Published.Select<SendEmailRequested>().Single().Context.Message;
        sent.To.Should().Be("Ap@Client.test");
        sent.Subject.Should().Be("Invoice INV-1");
        sent.HtmlBody.Should().Be("<p>Hello</p>");
        sent.FromName.Should().Be("Agency Billing");
        sent.ReplyTo.Should().Be("billing@agency.test");
        sent.Source.Should().Be("client-portal");
    }

    [Fact]
    public void The_message_type_is_the_one_notification_service_consumes()
    {
        // MassTransit routes by this full name; changing the namespace or name would silently send mail nowhere.
        typeof(SendEmailRequested).FullName.Should().Be("Onepunch.Common.Lib.DTO.SendEmailRequested");
    }

    [Fact]
    public void No_reply_address_or_sender_name_is_sent_when_none_is_configured()
    {
        var message = NotificationEmailSender.Prepare(new EmailSettings { FromName = " ", ReplyTo = "" }, "ap@client.test", "s", "<p>b</p>");

        message.FromName.Should().BeNull();
        message.ReplyTo.Should().BeNull();
    }

    [Fact]
    public void Line_breaks_in_the_subject_cannot_inject_headers()
    {
        var message = NotificationEmailSender.Prepare(Settings, "ap@client.test", "Invoice\r\nBcc: attacker@evil.test", "x");

        message.Subject.Should().Be("InvoiceBcc: attacker@evil.test");
    }

    [Theory]
    [InlineData("a@client.test, b@client.test")]
    [InlineData("a@client.test;b@client.test")]
    [InlineData("Name <a@client.test>")]
    [InlineData("a@client.test\r\nbcc: x@y.test")]
    [InlineData("not an address")]
    [InlineData("")]
    public void Anything_but_a_single_valid_address_is_refused(string to) =>
        FluentActions.Invoking(() => NotificationEmailSender.Prepare(Settings, to, "s", "b")).Should().Throw<ArgumentException>();

    [Theory]
    [InlineData("", "<p>b</p>")]
    [InlineData("  ", "<p>b</p>")]
    [InlineData("s", "")]
    [InlineData("s", "   ")]
    public void An_empty_subject_or_body_is_refused(string subject, string body) =>
        FluentActions.Invoking(() => NotificationEmailSender.Prepare(Settings, "a@client.test", subject, body)).Should().Throw<ArgumentException>();

    [Fact]
    public void An_oversized_body_is_refused()
    {
        var huge = new string('x', NotificationEmailSender.MaxBodyLength + 1);

        FluentActions.Invoking(() => NotificationEmailSender.Prepare(Settings, "a@client.test", "s", huge)).Should().Throw<ArgumentException>();
    }

    [Fact]
    public async Task A_broker_that_cannot_be_reached_is_reported_to_the_caller()
    {
        var bus = new Mock<IPublishEndpoint>();
        bus.Setup(b => b.Publish(It.IsAny<SendEmailRequested>(), It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("broker down"));
        var sender = new NotificationEmailSender(bus.Object, Microsoft.Extensions.Options.Options.Create(Settings));

        var act = () => sender.SendAsync("a@client.test", "s", "<p>b</p>");

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("broker down");
    }

    [Fact]
    public async Task A_refused_message_is_never_published()
    {
        await using var provider = Provider();
        var harness = provider.GetRequiredService<ITestHarness>();
        await harness.Start();
        await using var scope = provider.CreateAsyncScope();

        var act = () => scope.ServiceProvider.GetRequiredService<IEmailSender>().SendAsync("a@x.test, b@x.test", "s", "b");

        await act.Should().ThrowAsync<ArgumentException>();
        (await harness.Published.Any<SendEmailRequested>()).Should().BeFalse();
    }
}
