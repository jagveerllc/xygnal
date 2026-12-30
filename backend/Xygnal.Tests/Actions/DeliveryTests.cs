using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Jagveer.Platform.Runtime.Accounts;
using Jagveer.Platform.Runtime.SignIn;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using SkiaSharp;
using Xygnal.Application.Actions;
using Xygnal.Application.Growth;
using Xygnal.Domain.Actions;
using Xygnal.Domain.Growth;
using Xygnal.Infrastructure.Actions;

namespace Xygnal.Tests.Actions;

public sealed class DeliveryTests : IDisposable
{
    private readonly XygnalDbContext db = TestDb.Create();
    private readonly Actor actor = TestDb.Owner();
    private readonly Product product;
    private readonly Remote remote = new();
    private readonly FakeClock clock = new() { Value = new(2026, 1, 5, 13, 0, 0, TimeSpan.Zero) };
    private Action? authorityLookup;
    private readonly TestAuthority authority;
    private readonly AppInstance site = new("xygnal", "https://app.example.org");
    private readonly DeliveryOptions delivery;
    private readonly XygnalHandlers app;
    private readonly Dispatcher worker;
    private readonly GrantInput key;
    private static readonly string Secret = "whsec_" + Convert.ToBase64String(new byte[32]);
    private readonly CancellationToken ct = CancellationToken.None;

    public DeliveryTests()
    {
        product = new Product { WorkspaceId = actor.WorkspaceId, Name = "Example Arcade" };
        db.Products.Add(product);
        db.SaveChanges();
        delivery = new DeliveryOptions
        {
            Enabled = true, AllowUserTokens = true,
            Caxadia = { Enabled = true, Origin = "https://caxadia.example.org" },
            Resend = { Enabled = true, Senders = { [actor.WorkspaceId.ToString()] = new() { [product.Id.ToString()] = "marketing@example.org" } } },
            X = { Enabled = true, CostApproved = true },
            Instagram = { Enabled = true, AdvancedAccess = true },
            LinkedIn = { Enabled = true }
        };
        authority = new TestAuthority(actor, () => authorityLookup?.Invoke());
        app = AppAt(site);
        worker = app.Create<Dispatcher>();
        key = new GrantInput(product.Id, "caxadia", SecretTokens.Create("caxk_"), clock.Value.AddDays(5), CanPublish: true);
    }

    private XygnalHandlers AppAt(AppInstance address) => new(db, authority, clock, services => services
        .AddSingleton(address).AddSingleton(Options.Create(delivery)).AddSingleton<IHttpClientFactory>(remote));

    public void Dispose()
    {
        app.Dispose();
        db.Dispose();
    }

    private Task<ConnectedAccount> Connect(string channel = "caxadia") => app.Send(new ConnectAccountCommand(actor, key with { Channel = channel }));

    private Task<ActionView> Save(ActionDraft draft, Guid? id = null) => app.Send(new SaveActionCommand(actor, id, draft));

    private Task<ActionView> Decide(Guid id, string step, ActionDecision input) => app.Send(new DecideActionCommand(actor, id, step, input));

    private static Task<int> Refused(Func<Task> operation) => XygnalHandlers.RefusedAsync(operation);

    [Fact]
    public async Task ManualKeepsHistoryAndDoesNotSend()
    {
        var draft = new ActionDraft(product.Id, "Submit", "A demo", "reddit", "https://www.reddit.com/");
        var saved = await Save(draft);
        Assert.True(saved.Status == "draft");
        await Refused(() => Save(draft));
        var reviewed = await Decide(saved.Id, "submit", new(saved.Revision));
        await Refused(() => Decide(saved.Id, "approve", new(reviewed.Revision)));
        var ready = await Decide(saved.Id, "ready", new(reviewed.Revision));
        var done = await Decide(saved.Id, "complete", new(ready.Revision,"Posted manually."));
        Assert.Equal("completed", done.Status);
        Assert.Equal(4, await db.WorkChanges.CountAsync());
        Assert.Empty(db.Deliveries);
        Assert.Equal(0, remote.Sends);
        Assert.Equal(done, await app.Send(new GetActionQuery(actor, saved.Id)));
        actor.WorkspaceId = Guid.NewGuid();
        Assert.Empty((await app.Send(new ListActionsQuery(actor))).Items);
        Assert.Equal(404, await Refused(() => app.Send(new GetActionQuery(actor, saved.Id))));
        await Refused(() => Save(draft));
    }

    [Fact]
    public async Task NoAuthorityFromAServiceKey()
    {
        await Connect();
        var review = await Review("caxadia");
        actor.IsDelegated = true;
        actor.Scopes = ["read","drafts"];
        Assert.Empty((await app.Send(new ListActionsQuery(actor))).Items);
        Assert.Equal(404, await Refused(() => app.Send(new GetActionQuery(actor, review.Id))));
        await Refused(() => Preview(review));
        await Refused(() => Connect());
        Assert.Equal(0, remote.Sends);
    }

    [Fact]
    public async Task ApprovalIsBoundToOneHumanRevisionAndExpiry()
    {
        await Connect();
        var a = await Review("caxadia");
        var preview = await Preview(a);
        var owner = actor.UserId;
        actor.UserId = Guid.NewGuid();
        await Refused(() => Approve(a,preview));
        actor.UserId = owner;
        clock.Value = clock.Value.AddMinutes(11);
        await Refused(() => Approve(a,preview));
        preview = await Preview(a);
        var edit = await Save(new ActionDraft(product.Id,"Edit","Updated","caxadia",
            Revision:a.Revision, ConnectionId:a.ConnectionId, Audience:"team"), a.Id);
        var again = await Decide(a.Id, "submit", new(edit.Revision));
        await Refused(() => Approve(again,preview));
        Assert.Empty(db.Deliveries);
    }

    [Theory]
    [InlineData("membership")]
    [InlineData("quota")]
    [InlineData("expiry")]
    [InlineData("pause")]
    [InlineData("provider")]
    public async Task RevocationAfterApprovalStopsDelivery(string failure)
    {
        await Connect();
        var a = await Review("caxadia");
        var preview = await Preview(a);
        await Approve(a,preview);
        switch (failure)
        {
            case "membership": actor.Role = "Member"; break;
            case "quota": actor.SetLimit("messages", 0); break;
            case "expiry": clock.Value = clock.Value.AddHours(1); break;
            case "pause": delivery.Enabled = false; break;
            case "provider": remote.Allowed = false; break;
        }
        await worker.RunOnceAsync(ct);
        Assert.Equal(0, remote.Sends);
        Assert.Equal("canceled",db.WorkItems.Single().Status);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ApprovalCannotExpireDuringFinalAuthorityLookup(bool monthBoundary)
    {
        if (monthBoundary)
        {
            clock.Value = new(2026, 1, 31, 23, 59, 59, TimeSpan.Zero);
            await app.Send(new ConnectAccountCommand(actor, key with { ExpiresAt = clock.Value.AddDays(1) }));
        }
        else await Connect();
        var action = await Review("caxadia");
        await Approve(action, await Preview(action));
        if (!monthBoundary) clock.Value = clock.Value.AddMinutes(30).AddSeconds(-1);
        var lookups = 0;
        authorityLookup = () => { if (++lookups == 3) clock.Value = clock.Value.AddSeconds(2); };
        Assert.True(await worker.RunOnceAsync(ct));
        Assert.Equal("canceled", db.WorkItems.Single().Status);
        Assert.Equal(0, remote.Sends);
    }

    [Fact]
    public async Task What_people_may_do_has_to_be_known_before_a_message_goes_or_is_canceled()
    {
        await Connect();
        var action = await Review("caxadia");
        await Approve(action, await Preview(action));
        var (lookups, unknown) = (0, 1);
        authorityLookup = () => { if (++lookups == unknown) throw new AccountsUnavailableException(); };
        // Before it takes the message, and again right before the message goes.
        foreach (var lookup in new[] { 1, 2, 3 })
        {
            (lookups, unknown) = (0, lookup);
            Assert.False(await worker.RunOnceAsync(ct));
            Assert.Equal(("queued", null), (db.WorkItems.Single().Status, db.Deliveries.Single().StartedAt));
        }
        Assert.Equal(0, remote.Sends);
        unknown = 0;
        Assert.True(await worker.RunOnceAsync(ct));
        Assert.Equal(("published", 1), (db.WorkItems.Single().Status, remote.Sends));

        // Nobody has to be asked about an approval that has ended.
        action = await Review("caxadia");
        await Approve(action, await Preview(action));
        clock.Value = clock.Value.AddHours(1);
        (lookups, unknown) = (0, 1);
        Assert.True(await worker.RunOnceAsync(ct));
        Assert.Equal("canceled", db.WorkItems.Single(w => w.Id == action.Id).Status);
    }

    [Fact]
    public async Task OnePersonsMessageDoesNotHoldUpAnothers()
    {
        await Connect();
        var first = await Review("caxadia");
        await Approve(first, await Preview(first));
        clock.Value = clock.Value.AddMinutes(1);
        var second = await Review("caxadia", title: "Share the second one");
        await Approve(second, await Preview(second));
        authority.Unknown.Add(db.Deliveries.Single(d => d.WorkItemId == first.Id).ApproverId = Guid.NewGuid());
        await db.SaveChangesAsync(ct);
        Assert.True(await worker.RunOnceAsync(ct));
        Assert.Equal(("queued", "published"), (db.WorkItems.Single(w => w.Id == first.Id).Status, db.WorkItems.Single(w => w.Id == second.Id).Status));
        Assert.False(await worker.RunOnceAsync(ct));
    }

    [Fact]
    public async Task A_worker_skips_a_delivery_claimed_after_it_read_the_queue()
    {
        await Connect();
        var first = await Review("caxadia");
        await Approve(first, await Preview(first));
        clock.Value = clock.Value.AddMinutes(1);
        var second = await Review("caxadia", title: "Share the second one");
        await Approve(second, await Preview(second));
        authority.Unknown.Add(db.Deliveries.Single(d => d.WorkItemId == first.Id).ApproverId = Guid.NewGuid());
        await db.SaveChangesAsync(ct);

        // While this worker checks the first approver, another takes the second message.
        authorityLookup = () =>
        {
            authorityLookup = null;
            var item = db.WorkItems.Single(w => w.Id == second.Id);
            db.WorkChanges.Add(item.Change(null, clock.Value, "dispatching"));
            db.Deliveries.Single(d => d.WorkItemId == second.Id).StartedAt = clock.Value;
            db.SaveChanges();
        };
        Assert.False(await worker.RunOnceAsync(ct));
        Assert.Equal("dispatching", db.WorkItems.Single(w => w.Id == second.Id).Status);
        clock.Value = clock.Value.AddMinutes(6);
        Assert.True(await worker.RunOnceAsync(ct));
        Assert.Equal("uncertain", db.WorkItems.Single(w => w.Id == second.Id).Status);
        Assert.Equal(0, remote.Sends);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AMessageThatNeverWentGivesItsPlaceInTheMonthBack(bool canceled)
    {
        actor.SetLimit("messages", 1);
        await Connect();
        var action = await Review("caxadia");
        var approved = await Approve(action, await Preview(action));
        Assert.Equal(1, db.MessageCounters.Single().Count);
        var next = await Review("caxadia", title: "Share the next one");
        await Refused(() => Preview(next));
        if (canceled) await Decide(action.Id, "cancel", new(approved.Revision));
        else
        {
            remote.Allowed = false;
            Assert.True(await worker.RunOnceAsync(ct));
            remote.Allowed = true;
        }
        Assert.Equal("canceled", db.WorkItems.Single(w => w.Id == action.Id).Status);
        Assert.Equal((0, 0), (db.MessageCounters.Single().Count, remote.Sends));
        await Approve(next, await Preview(next));
        Assert.True(await worker.RunOnceAsync(ct));
        Assert.Equal((1, 1), (db.MessageCounters.Single().Count, remote.Sends));
    }

    [Theory]
    [InlineData(402, """{"title":"Not in this plan","detail":"This Team's plan doesn't include publishing."}""", "failed", "The provider declined this request (402). This Team's plan doesn't include publishing.")]
    [InlineData(409, """{"title":"Choose a handle first"}""", "failed", "The provider declined this request (409). Choose a handle first")]
    [InlineData(403, "<html>", "failed", "The provider declined this request (403).")]
    [InlineData(400, """{"detail":"a\u0000b"}""", "failed", "The provider declined this request (400).")]
    [InlineData(408, "{}", "uncertain", "The provider may have accepted this. Verify it manually. There will be no automatic retry.")]
    [InlineData(502, "{}", "uncertain", "The provider may have accepted this. Verify it manually. There will be no automatic retry.")]
    public async Task A_refusal_is_final_and_says_why(int status, string answer, string result, string problem)
    {
        await Connect();
        var action = await Review("caxadia");
        await Approve(action, await Preview(action));
        remote.Refusal = () => new((HttpStatusCode)status) { Content = new StringContent(answer) };
        Assert.True(await worker.RunOnceAsync(ct));
        Assert.Equal((result, problem), (db.WorkItems.Single().Status, db.WorkItems.Single().Problem));
        Assert.False(await worker.RunOnceAsync(ct));
        Assert.Equal(1, remote.Sends);
    }

    [Fact]
    public async Task CrashAndAmbiguousResponseCannotRepeatSubmission()
    {
        await Connect();
        var a = await Review("caxadia");
        var preview = await Preview(a);
        await Approve(a,preview);
        await Refused(() => Approve(a,preview));
        remote.Timeout = true;
        Assert.True(await worker.RunOnceAsync(ct));
        Assert.Equal("uncertain",db.WorkItems.Single().Status);
        db.WorkItems.Single().Status = "dispatching";
        await db.SaveChangesAsync(ct);
        clock.Value = clock.Value.AddDays(2);
        Assert.True(await worker.RunOnceAsync(ct));
        Assert.False(await worker.RunOnceAsync(ct));
        Assert.Equal("uncertain",db.WorkItems.Single().Status);
        Assert.Equal(1, remote.Sends);
        Assert.Equal(db.Deliveries.Single().Id.ToString(), remote.Key);
        Assert.Equal("team", JsonDocument.Parse(remote.Body!).RootElement.GetProperty("audience").GetString());
    }

    [Theory]
    [InlineData("x","/2/tweets")]
    [InlineData("linkedin","/v2/ugcPosts")]
    [InlineData("instagram","/123/media_publish")]
    [InlineData("caxadia","/api/posts")]
    public async Task ApprovedPostUsesCorrectProviderRoute(string channel,string path)
    {
        await Connect(channel);
        var a = await Review(channel);
        var preview = await Preview(a);
        await Approve(a,preview);
        Assert.True(await worker.RunOnceAsync(ct));
        Assert.False(await worker.RunOnceAsync(ct));
        Assert.Equal("published",db.WorkItems.Single().Status);
        Assert.Equal(path,remote.Path);
        Assert.Equal(1, remote.Sends);
    }

    [Theory]
    [InlineData("x", "<html>")]
    [InlineData("x", "[]")]
    [InlineData("linkedin", "")]
    [InlineData("instagram", "<html>")]
    [InlineData("caxadia", "\"ok\"")]
    public async Task An_answer_that_isnt_the_providers_leaves_the_result_open(string channel, string answer)
    {
        await Connect(channel);
        var action = await Review(channel);
        await Approve(action, await Preview(action));
        remote.Refusal = () => new(HttpStatusCode.OK) { Content = new StringContent(answer) };
        Assert.True(await worker.RunOnceAsync(ct));
        Assert.Equal((DeliveryReceipt.Uncertain.Status, DeliveryReceipt.Uncertain.Problem),
            (db.WorkItems.Single().Status, db.WorkItems.Single().Problem));
        Assert.False(await worker.RunOnceAsync(ct));
        Assert.Equal(1, remote.Sends);
    }

    [Theory]
    [InlineData("<html>")]
    [InlineData("null")]
    public async Task An_image_that_Instagram_gives_no_number_is_declined(string answer)
    {
        await Connect("instagram");
        var action = await Review("instagram");
        await Approve(action, await Preview(action));
        remote.Staged = answer;
        Assert.True(await worker.RunOnceAsync(ct));
        Assert.Equal(("canceled", "Instagram declined this image."), (db.WorkItems.Single().Status, db.WorkItems.Single().Problem));
        Assert.Equal(0, remote.Sends);
    }

    [Fact]
    public async Task ProviderIsDisabledWithoutHttpsAndExplicitConfiguration()
    {
        using var local = AppAt(site with { PublicUrl = "http://localhost" });
        await local.Refused(new ConnectAccountCommand(actor, key));
        delivery.Caxadia.Enabled = false;
        await Refused(() => Connect());
        delivery.X.CostApproved = false;
        await Refused(() => Connect("x"));
        Assert.Empty(db.ChannelGrants);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(null)]
    public async Task CaxadiaArticleAndLegacyKeysAreReadOnly(bool? permission)
    {
        remote.PostPermission = permission;
        await Connect();
        var grant = db.ChannelGrants.Single();
        Assert.True(grant.CanRead);
        Assert.False(grant.CanPublish);
        await Refused(() => Review("caxadia"));
        Assert.Equal(0, remote.Sends);
    }

    [Fact]
    public async Task HostedCaxadiaMustUseSameWorkspace()
    {
        actor.ExternalId = "ws_a";
        await Refused(() => Connect());
        Assert.Empty(db.ChannelGrants);
    }

    [Fact]
    public async Task CaxadiaRejectsWorkspaceChangesAfterApproval()
    {
        actor.ExternalId = remote.ExternalId = "team-a";
        await Connect();
        var action = await Review("caxadia");
        await Approve(action, await Preview(action));
        remote.ExternalId = "team-b";
        Assert.True(await worker.RunOnceAsync(ct));
        Assert.Equal("canceled", db.WorkItems.Single().Status);
        Assert.Equal(0, remote.Sends);
    }

    [Fact]
    public async Task CaxadiaChecksTeamByWorkspaceInsteadOfAuthorAndRechecksBeforeReadingReplies()
    {
        actor.ExternalId = remote.ExternalId = "team-a";
        await Connect();
        var action = await Review("caxadia", replyTo: Guid.NewGuid());
        remote.ParentWorkspace = Guid.NewGuid();
        await Refused(() => Preview(action));
        remote.ParentWorkspace = remote.Workspace;
        await Approve(action, await Preview(action));
        Assert.True(await worker.RunOnceAsync(ct));
        Assert.Equal("published", db.WorkItems.Single().Status);
        Assert.Equal(1, remote.Sends);
        var replies = await app.Send(new ListRepliesQuery(actor, action.Id));
        Assert.Single(replies);
        remote.WrongThread = true;
        await Refused(() => app.Send(new ListRepliesQuery(actor, action.Id)));
        remote.WrongThread = false;
        remote.ExternalId = "team-b";
        await Refused(() => app.Send(new ListRepliesQuery(actor, action.Id)));
    }

    [Fact]
    public async Task UnmatchedCaxadiaReceiptRequiresReconciliation()
    {
        await Connect();
        var action = await Review("caxadia");
        await Approve(action, await Preview(action));
        remote.WrongReceipt = true;
        Assert.True(await worker.RunOnceAsync(ct));
        Assert.Equal("uncertain", db.WorkItems.Single().Status);
        Assert.False(await worker.RunOnceAsync(ct));
        Assert.Equal(1, remote.Sends);
    }

    [Fact]
    public async Task RedditRemainsManualAndRestrictedCaxadiaReplyIsBlocked()
    {
        await Refused(() => Connect("reddit"));
        await Connect();
        var a = await Review("caxadia",replyTo:Guid.NewGuid());
        await Refused(() => Preview(a));
        Assert.Equal(0, remote.Sends);
    }

    [Fact]
    public async Task ErasureRemovesPendingContentAndRevisions()
    {
        var contact = await Mail();
        var a = await Review("resend",contact);
        var preview = await Preview(a);
        Assert.Equal(contact.Email,preview.Recipient);
        Assert.Contains(contact.OptOutToken,preview.FinalBody);
        await Approve(a,preview);
        await app.Send(new DeleteContactCommand(actor, contact.Id, contact.Revision));
        Assert.False(await worker.RunOnceAsync(ct));
        Assert.Null(db.WorkItems.Single().ContactId);
        Assert.Empty(db.WorkItems.Single().Body);
        Assert.Empty(db.WorkChanges);
    }

    [Fact]
    public async Task OptOutAndCorrectionsInvalidatePreviewAndPendingWork()
    {
        var contact = await Mail();
        var a = await Review("resend",contact);
        var preview = await Preview(a);
        contact.Revision++;
        await db.SaveChangesAsync(ct);
        await Refused(() => Approve(a,preview));
        await Approve(a,await Preview(a));
        await ContactConsent.SuppressAsync(db, contact, null, "Asked by phone.", false, clock.Value, ct);
        await db.SaveChangesAsync(ct);
        Assert.False(await worker.RunOnceAsync(ct));
        Assert.Equal("canceled",db.WorkItems.Single().Status);
    }

    [Fact]
    public async Task EmailRequiresVerifiedCallbackAndBouncesWinOverDelayedEvents()
    {
        var contact = await Mail();
        var a = await Review("resend",contact);
        await Approve(a,await Preview(a));
        await worker.RunOnceAsync(ct);
        var row = db.WorkItems.Single();
        Assert.Equal("accepted",row.Status);
        Assert.Contains("List-Unsubscribe-Post",remote.Body);
        Assert.Equal(db.Deliveries.Single().Id.ToString(),remote.Key);
        var timestamp = clock.Value.ToUnixTimeSeconds().ToString();
        async Task Callback(string id,string kind,bool tamper=false,string suffix="")
        {
            var body = JsonSerializer.Serialize(new { type="email." + kind, data = new { email_id=row.Receipt, to=new[] { "builder@example.org" } } });
            var hash = HMACSHA256.HashData(new byte[32],Encoding.UTF8.GetBytes($"{id}.{timestamp}.{body}"));
            await app.Send(new ReceiveResendEventCommand(row.ConnectionId!.Value,id,timestamp,"v1," + Convert.ToBase64String(hash) + suffix,
                Encoding.UTF8.GetBytes(body + (tamper ? " " : ""))));
        }
        Assert.Equal(401, await Refused(() => Callback("m1","bounced",true)));
        Assert.Equal(401, await Refused(() => Callback("m1","delivered", suffix: new string('x', 2049))));
        Assert.Equal(401, await Refused(() => Callback("m1","delivered", suffix: string.Concat(Enumerable.Repeat(" v1,invalid", 10)))));
        Assert.Empty(db.DeliveryEvents);
        await Callback("m1","delivered");
        await Callback("m1","delivered");
        Assert.Equal("delivered",row.Status);
        Assert.Equal(1,db.DeliveryEvents.Count());
        await Callback("m2","complained");
        await Callback("m3","sent");
        Assert.Equal("bounced",row.Status);
        Assert.False(contact.Consent);
        db.ChannelGrants.Single().ProtectedWebhook = "invalid-after-a-key-rotation";
        await db.SaveChangesAsync();
        Assert.Equal(401, await Refused(() => Callback("m4","delivered")));
    }

    [Fact]
    public async Task LateComplaintAfterReconciliationStillSuppressesAndCancelsPendingEmail()
    {
        var contact = await Mail();
        var first = await Review("resend", contact);
        await Approve(first, await Preview(first));
        remote.Timeout = true;
        await worker.RunOnceAsync(ct);
        var row = db.WorkItems.Single();
        var delivery = db.Deliveries.Single();
        Assert.Equal("uncertain", row.Status);
        await Decide(row.Id, "reconcile", new(row.Revision, "Provider dashboard checked"));
        Assert.Equal("checked", row.Status);
        var next = await Review("resend", contact);
        await Approve(next, await Preview(next));
        var receipt = Guid.NewGuid();
        var timestamp = clock.Value.ToUnixTimeSeconds().ToString();
        var body = JsonSerializer.Serialize(new { type = "email.complained", data = new {
            email_id = receipt, to = new[] { contact.Email }, tags = new { xygnal_delivery = delivery.Id } } });
        var hash = HMACSHA256.HashData(new byte[32], Encoding.UTF8.GetBytes($"late.{timestamp}.{body}"));
        for (var i = 0; i < 2; i++)
            await app.Send(new ReceiveResendEventCommand(row.ConnectionId!.Value, "late", timestamp, "v1," + Convert.ToBase64String(hash),
                Encoding.UTF8.GetBytes(body)));
        Assert.Equal("bounced", row.Status);
        Assert.Equal(receipt.ToString(), row.Receipt);
        Assert.Single(db.DeliveryEvents);
        Assert.True(db.EmailSuppressions.Single().Permanent);
        Assert.False(contact.Consent);
        Assert.Equal("canceled", db.WorkItems.Single(w => w.Id == next.Id).Status);
        Assert.False(await worker.RunOnceAsync(ct));
        Assert.Equal(1, remote.Sends);
    }

    private async Task<Contact> Mail()
    {
        await app.Send(new ConnectAccountCommand(actor, key with { Channel="resend", Token="re_TEST_TEST", WebhookSecret=Secret, Author="marketing@example.org" }));
        var contact = new Contact { WorkspaceId=actor.WorkspaceId, ProductId=product.Id, Consent=true, Email="builder@example.org" };
        contact.AddressKey = GrowthRules.AddressKey(product.Id,contact.Email);
        db.Contacts.Add(contact);
        await db.SaveChangesAsync(ct);
        return contact;
    }

    private async Task<ActionView> Review(string channel, Contact? contact=null,Guid? replyTo=null,string title="Share launch")
    {
        string? photo = null;
        if (channel=="instagram")
        {
            using var bmp = new SKBitmap(320,320);
            bmp.Erase(SKColors.Green);
            using var jpeg = bmp.Encode(SKEncodedImageFormat.Jpeg,90);
            photo = Convert.ToBase64String(jpeg.ToArray());
        }
        var d = new ActionDraft(product.Id,title,"New demo",channel,ConnectionId:db.ChannelGrants.Single().Id,
            Audience:channel=="caxadia"?"team":channel=="resend"?"recipient":"public", ContactId:contact?.Id,
            ReplyToId:replyTo, Subject:contact==null?null:"Launch", AltText:photo==null?null:"Green",ImageBase64:photo);
        var a = await Save(d);
        return await Decide(a.Id, "submit", new(a.Revision));
    }
    private async Task<ActionPreview> Preview(ActionView a) =>
        await app.Send(new PreviewActionCommand(actor, a.Id, a.Revision));
    private Task<ActionView> Approve(ActionView a,ActionPreview preview) =>
        Decide(a.Id, "approve", new(a.Revision,PreviewToken:preview.PreviewToken));

    private sealed class Remote : HttpMessageHandler,IHttpClientFactory
    {
        public int Sends;
        public bool Timeout;
        public Func<HttpResponseMessage>? Refusal;
        public string? Staged;
        public bool Allowed = true;
        public bool? PostPermission = true;
        public readonly Guid Workspace = Guid.NewGuid();
        public Guid? ParentWorkspace;
        public string ExternalId = "ws_personal";
        public bool WrongThread, WrongReceipt;
        private Guid? replyTo;
        private readonly Guid published = Guid.NewGuid();
        public string? Key,Body,Path;
        public HttpClient CreateClient(string name) => new(this,false);
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (request.Method == HttpMethod.Get)
                return Json(path switch
                {
                    "/api/workspaces" => new[] { new { id=Workspace, externalId=ExternalId, slug="builder", kind="Team", role="Owner", canPublish=Allowed, canPublishPosts=PostPermission, entitlements=new { included=true } } },
                    "/2/users/me" => new { data=new { id="555",username="builder" } },
                    "/v2/userinfo" => new { sub="123",name="Builder" },
                    "/me" => new { user_id="123",account_type="BUSINESS",username="builder" },
                    "/456" => new { status_code="FINISHED" },
                    _ when path == "/api/posts/" + published => new {
                        post = Post(WrongThread ? Guid.NewGuid() : published),
                        replies = new[] {
                            new { audience = "team", workspaceId = Workspace, status = "published", replyToId = published, body = "A reply" },
                            new { audience = "team", workspaceId = Guid.NewGuid(), status = "published", replyToId = published, body = "Other team" }
                        }
                    },
                    _ => new { post = new { audience=ParentWorkspace != null ? "team" : "instance", status="published",
                        canReply=true, id=path.Split('/').Last(), workspaceId=ParentWorkspace, author=new { id=Guid.NewGuid() } } }
                });
            if (path=="/123/media") return Staged is { } staged ? new(HttpStatusCode.OK) { Content = new StringContent(staged) } : Json(new { id="456" });
            Key = request.Headers.TryGetValues("Idempotency-Key",out var keys)?keys.First():null;
            Body = await request.Content!.ReadAsStringAsync(ct);
            Sends++;
            Path = path;
            if (Timeout) throw new HttpRequestException();
            if (Refusal != null) return Refusal();
            if (path=="/2/tweets") return Json(new { data=new { id="222" } });
            if (path == "/api/posts")
            {
                using var doc = JsonDocument.Parse(Body);
                var target = doc.RootElement.GetProperty("replyToId");
                replyTo = target.ValueKind == JsonValueKind.Null ? null : target.GetGuid();
                return Json(Post(published));
            }
            return Json(new { id=Guid.NewGuid(), audience="team", status="published" });
        }
        private object Post(Guid id) => new { id, audience="team", status="published", kind="post", replyToId=replyTo,
            workspaceId = WrongReceipt ? Guid.NewGuid() : Workspace, author = new { id=ExternalId } };
        private static HttpResponseMessage Json(object result) =>
            new(HttpStatusCode.OK) { Content=JsonContent.Create(result, options: new JsonSerializerOptions
                { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull }) };
    }
}
