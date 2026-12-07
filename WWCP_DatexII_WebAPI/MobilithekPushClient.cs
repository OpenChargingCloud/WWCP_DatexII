/*
 * Copyright (c) 2014-2026 GraphDefined GmbH <achim.friedland@graphdefined.com>
 * This file is part of WWCP DatexII <https://github.com/OpenChargingCloud/WWCP_DatexII>
 *
 * Licensed under the Affero GPL license, Version 3.0 (the "License");
 * you may not use this file except in compliance with the License.
 * You may obtain a copy of the License at
 *
 *     http://www.gnu.org/licenses/agpl.html
 *
 * Unless required by applicable law or agreed to in writing, software
 * distributed under the License is distributed on an "AS IS" BASIS,
 * WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
 * See the License for the specific language governing permissions and
 * limitations under the License.
 */

#region Usings

using System.Text;
using System.IO.Compression;
using System.Net.Security;
using System.Threading.Channels;
using System.Security.Cryptography.X509Certificates;

using Newtonsoft.Json;

using org.GraphDefined.Vanaheimr.Hermod;
using org.GraphDefined.Vanaheimr.Hermod.HTTP;

using cloud.charging.open.protocols.DatexII.v3.POI3;
using cloud.charging.open.protocols.DatexII.v3.Common;
using cloud.charging.open.protocols.DatexII.v3.EnergyInfrastructure;

#endregion

namespace cloud.charging.open.protocols.DatexII.v3.WebAPI
{

    /// <summary>
    /// The result of a push to the Mobilithek.
    /// </summary>
    /// <param name="IsSuccess">Whether the Mobilithek took the publication.</param>
    /// <param name="StatusCode">The HTTP status code of the response, if there was one.</param>
    /// <param name="Description">What went wrong, if anything.</param>
    public sealed record MobilithekPushResult(Boolean  IsSuccess,
                                              UInt32?  StatusCode,
                                              String?  Description);

    /// <summary>
    /// A publication was pushed to the Mobilithek, or the push failed.
    /// </summary>
    /// <param name="Sender">The push client.</param>
    /// <param name="PublicationId">The publication of the Mobilithek pushed to.</param>
    /// <param name="Publication">The table or status publication.</param>
    /// <param name="Result">The result.</param>
    public delegate void OnMobilithekPushDelegate(MobilithekPushClient  Sender,
                                                  UInt64                PublicationId,
                                                  APayloadPublication   Publication,
                                                  MobilithekPushResult  Result);


    /// <summary>
    /// Pushes DATEX II Energy Infrastructure publications to the German national access point, the Mobilithek, as its
    /// guideline for AFIR recharging offers wants them: two publications of the data provider, a static one taking the
    /// table publications and a dynamic one taking the status publications, both pushed over HTTPS, as the JSON of the
    /// Mobilithek profile 01-00-00. The status is in its message container, as a snapshotPush or, for a delta, a
    /// deltaPush. Each push is a POST to the publication URL followed by the publication identification, authenticated
    /// by the machine certificate of the data provider's organisation (mutual TLS), gzip compressed by default.
    /// </summary>
    /// <remarks>
    /// Attached to a POI3ToDatexIIPublisher, it pushes its publications one after the other, in their order. A table
    /// that could not be pushed is pushed again before the next status publication. After a status publication could not
    /// be pushed, the Mobilithek misses a change, so the next status publication pushed is the full status, a snapshot,
    /// rather than a delta. A push that failed for a passing reason (no answer, 408, 429 or 5xx) is also tried again
    /// without waiting for the next publication: after RetryDelay, then twice as long each time up to MaxRetryDelay, the
    /// pending table and the full status as they are then. 400, 403 and 404 tell a wrong configuration and are not tried
    /// again until the next publication. For the Mobilithek profile, create the publisher with its delta interval and
    /// snapshot rules (MobilithekStatusDeltaInterval, MobilithekSnapshotInterval and MobilithekMaxDeltasPerSnapshot).
    /// </remarks>
    public sealed class MobilithekPushClient : IAsyncDisposable
    {

        #region Data

        /// <summary>
        /// The publication URL of the Mobilithek: a publication identification is appended to it.
        /// </summary>
        public static readonly URL DefaultPublicationURL = URL.Parse("https://mobilithek.info:8443/mobilithek/api/v1.0/publication/");

        private readonly HTTPClient                        httpClient;
        private readonly Channel<Func<Task>>               work           = Channel.CreateUnbounded<Func<Task>>(new UnboundedChannelOptions { SingleReader = true });
        private          Task?                             worker;
        private          POI3ToDatexIIPublisher?           publisher;

        private readonly CancellationTokenSource           disposed       = new();

        // Only the worker touches them.
        private          EnergyInfrastructureTablePublication?  pendingTable;
        private          Boolean                                snapshotNeeded;
        private          Boolean                                retryPlanned;
        private          TimeSpan                               nextRetryDelay;

        /// <summary>
        /// The default time before a failed push is tried again: five seconds.
        /// </summary>
        public static readonly TimeSpan DefaultRetryDelay     = TimeSpan.FromSeconds(5);

        /// <summary>
        /// The default longest time between two tries: five minutes.
        /// </summary>
        public static readonly TimeSpan DefaultMaxRetryDelay  = TimeSpan.FromMinutes(5);

        /// <summary>
        /// How long a push waits for a revocation list or an OCSP responder when it judges the certificate of the
        /// Mobilithek, before it goes ahead without the answer: three seconds, as a WWCP node waits.
        /// </summary>
        public static readonly TimeSpan RevocationWait         = TimeSpan.FromSeconds(3);

        #endregion

        #region Properties

        /// <summary>
        /// The publication of the Mobilithek taking the table publications (static data, without deltas).
        /// </summary>
        public UInt64   StaticPublicationId     { get; }

        /// <summary>
        /// The publication of the Mobilithek taking the status publications (dynamic data, with deltas).
        /// </summary>
        public UInt64   DynamicPublicationId    { get; }

        /// <summary>
        /// The publication URL: a publication identification is appended to it.
        /// </summary>
        public URL      PublicationURL          { get; }

        /// <summary>
        /// Whether the publications are pushed gzip compressed.
        /// </summary>
        public Boolean  Compress                { get; }

        /// <summary>
        /// The longest time a push may take.
        /// </summary>
        public TimeSpan RequestTimeout          { get; }

        /// <summary>
        /// The time before a push that failed for a passing reason is tried again; zero tries again only with the next
        /// publication.
        /// </summary>
        public TimeSpan RetryDelay              { get; }

        /// <summary>
        /// The longest time between two tries: the time doubles with every try until then.
        /// </summary>
        public TimeSpan MaxRetryDelay           { get; }

        #endregion

        #region Events

        /// <summary>
        /// A publication was pushed, or the push failed.
        /// </summary>
        public event OnMobilithekPushDelegate?  OnPush;

        #endregion

        #region Constructor(s)

        /// <summary>
        /// Push to the given publications of the Mobilithek.
        /// </summary>
        /// <param name="StaticPublicationId">The publication of the Mobilithek taking the table publications.</param>
        /// <param name="DynamicPublicationId">The publication of the Mobilithek taking the status publications.</param>
        /// <param name="MachineCertificate">The machine certificate of the data provider's organisation, with its private key, as the Mobilithek issued it.</param>
        /// <param name="TrustedRootCertificates">The root certificates the certificate of the Mobilithek is checked against, e.g. its certificate chain from mobilithek.info/help/download; else the roots of the operating system. Either way its revocation is asked online, for at most <see cref="RevocationWait"/>: what is revoked is refused, what could not be asked in time is not held against it.</param>
        /// <param name="PublicationURL">The publication URL; that of the Mobilithek by default.</param>
        /// <param name="Compress">Whether to push gzip compressed; true by default.</param>
        /// <param name="RequestTimeout">The longest time a push may take; 60 seconds by default.</param>
        /// <param name="RetryDelay">The time before a push that failed for a passing reason is tried again; five seconds by default, zero for none.</param>
        /// <param name="MaxRetryDelay">The longest time between two tries; five minutes by default.</param>
        public MobilithekPushClient(UInt64                           StaticPublicationId,
                                    UInt64                           DynamicPublicationId,
                                    X509Certificate2?                MachineCertificate        = null,
                                    IEnumerable<X509Certificate2>?   TrustedRootCertificates   = null,
                                    URL?                             PublicationURL            = null,
                                    Boolean                          Compress                  = true,
                                    TimeSpan?                        RequestTimeout            = null,
                                    TimeSpan?                        RetryDelay                = null,
                                    TimeSpan?                        MaxRetryDelay             = null)
        {

            if (RetryDelay < TimeSpan.Zero)
                throw new ArgumentException("The retry delay must not be negative!", nameof(RetryDelay));

            this.StaticPublicationId   = StaticPublicationId;
            this.DynamicPublicationId  = DynamicPublicationId;
            this.PublicationURL        = PublicationURL ?? DefaultPublicationURL;
            this.Compress              = Compress;
            this.RequestTimeout        = RequestTimeout ?? TimeSpan.FromSeconds(60);
            this.RetryDelay            = RetryDelay     ?? DefaultRetryDelay;
            this.MaxRetryDelay         = MaxRetryDelay  ?? DefaultMaxRetryDelay;
            this.nextRetryDelay        = this.RetryDelay;

            var roots                  = TrustedRootCertificates?.ToArray();

            this.httpClient            = new HTTPClient(this.PublicationURL,
                                                        RemoteCertificateValidator:  roots is { Length: > 0 }
                                                                                         ? ValidateBy(roots)
                                                                                         : ValidateByTheMachine,
                                                        ClientCertificates:          MachineCertificate is not null
                                                                                         ? [ MachineCertificate ]
                                                                                         : null);

            this.worker                = Task.Run(WorkAsync);

        }

        #endregion


        #region Attach(Publisher)

        /// <summary>
        /// Push every publication of the given publisher from now on, one after the other. Attach it before it starts,
        /// to push its first table and full status as well.
        /// </summary>
        /// <param name="Publisher">A publisher.</param>
        public void Attach(POI3ToDatexIIPublisher Publisher)
        {

            if (publisher is not null)
                throw new InvalidOperationException("A publisher is attached already!");

            publisher = Publisher;

            Publisher.OnTablePublication   += TablePublished;
            Publisher.OnStatusPublication  += StatusPublished;

        }

        private Task TablePublished(POI3ToDatexIIPublisher                Sender,
                                    EnergyInfrastructureTablePublication  Publication)
        {
            work.Writer.TryWrite(async () => {
                pendingTable = Publication;
                await PushPendingTableAsync();
            });
            return Task.CompletedTask;
        }

        private Task StatusPublished(POI3ToDatexIIPublisher                 Sender,
                                     EnergyInfrastructureStatusPublication  Publication,
                                     Boolean                                IsDelta)
        {
            work.Writer.TryWrite(async () => {

                // A status refers to its table.
                await PushPendingTableAsync();

                // After a failed push the Mobilithek misses a change: the full status rather than a delta.
                var status  = IsDelta && snapshotNeeded && Sender.CurrentStatusPublication is EnergyInfrastructureStatusPublication full
                                  ? full.AsDelta(false)
                                  : Publication;

                var result  = await PushStatusAsync(status);

                snapshotNeeded = !result.IsSuccess || (snapshotNeeded && status.IsDelta);

                Settled(result);

            });
            return Task.CompletedTask;
        }

        private async Task PushPendingTableAsync()
        {

            if (pendingTable is null)
                return;

            var result = await PushTableAsync(pendingTable);

            if (result.IsSuccess)
                pendingTable = null;

            Settled(result);

        }

        #endregion

        #region (private) Settled(Result) / RetryAsync()

        /// <summary>
        /// After a push: when nothing is pending any more, the next failure starts with the retry delay again; when the
        /// push failed for a passing reason, try again later, once.
        /// </summary>
        private void Settled(MobilithekPushResult Result)
        {

            if (pendingTable is null && !snapshotNeeded)
            {
                nextRetryDelay = RetryDelay;
                return;
            }

            if (Result.IsSuccess || !IsPassing(Result) || RetryDelay == TimeSpan.Zero || retryPlanned)
                return;

            retryPlanned    = true;

            var delay       = nextRetryDelay;
            nextRetryDelay  = TimeSpan.FromTicks(Math.Min(delay.Ticks * 2, Math.Max(MaxRetryDelay.Ticks, RetryDelay.Ticks)));

            _ = Task.Delay(delay, disposed.Token).ContinueWith(task => {
                    if (!task.IsCanceled)
                        work.Writer.TryWrite(RetryAsync);
                }, TaskScheduler.Default);

        }

        /// <summary>
        /// Try again what is pending: the table, and the full status as it is now.
        /// </summary>
        private async Task RetryAsync()
        {

            retryPlanned = false;

            await PushPendingTableAsync();

            if (snapshotNeeded && publisher?.CurrentStatusPublication is EnergyInfrastructureStatusPublication full)
            {

                var result = await PushStatusAsync(full.AsDelta(false));

                snapshotNeeded = !result.IsSuccess;

                Settled(result);

            }

        }

        /// <summary>
        /// Whether the push failed for a passing reason, so that trying again may succeed: no answer, 408, 429 or 5xx.
        /// </summary>
        private static Boolean IsPassing(MobilithekPushResult Result)

            => Result.StatusCode is null or 408 or 429 or >= 500;

        #endregion

        #region PushTableAsync (Publication, CancellationToken = default)

        /// <summary>
        /// Push the given table publication to the static publication.
        /// </summary>
        /// <param name="Publication">A table publication.</param>
        /// <param name="CancellationToken">A cancellation token.</param>
        public Task<MobilithekPushResult> PushTableAsync(EnergyInfrastructureTablePublication  Publication,
                                                         CancellationToken                     CancellationToken   = default)

            => PushAsync(StaticPublicationId,
                         Publication,
                         Publication.ToJSON(DatexIIJSONDialect.Mobilithek_01_00_00).ToString(Formatting.None),
                         CancellationToken);

        #endregion

        #region PushStatusAsync(Publication, CancellationToken = default)

        /// <summary>
        /// Push the given status publication to the dynamic publication: a snapshotPush, or a deltaPush when it is a delta.
        /// </summary>
        /// <param name="Publication">A status publication.</param>
        /// <param name="CancellationToken">A cancellation token.</param>
        public Task<MobilithekPushResult> PushStatusAsync(EnergyInfrastructureStatusPublication  Publication,
                                                          CancellationToken                      CancellationToken   = default)

            => PushAsync(DynamicPublicationId,
                         Publication,
                         Publication.ToJSON(DatexIIJSONDialect.Mobilithek_01_00_00).ToString(Formatting.None),
                         CancellationToken);

        #endregion


        #region (private) PushAsync(PublicationId, Publication, JSON, CancellationToken)

        private async Task<MobilithekPushResult> PushAsync(UInt64               PublicationId,
                                                           APayloadPublication  Publication,
                                                           String               JSON,
                                                           CancellationToken    CancellationToken)
        {

            MobilithekPushResult result;

            try
            {

                var content   = Encoding.UTF8.GetBytes(JSON);

                if (Compress)
                    content = GZip(content);

                var response  = await httpClient.POST(PublicationURL.Path + PublicationId.ToString(),
                                                      content,
                                                      HTTPContentType.Application.JSON_UTF8,
                                                      RequestTimeout:     RequestTimeout,
                                                      RequestBuilder:     builder => {
                                                                              if (Compress)
                                                                                  builder.SetContentEncoding("gzip");
                                                                          },
                                                      CancellationToken:  CancellationToken);

                var code      = response.HTTPStatusCode.Code;

                result        = response.HTTPStatusCode.IsSuccessful
                                    ? new MobilithekPushResult(true, code, null)
                                    : new MobilithekPushResult(false, code, code switch {
                                          400  => "The publication identification is invalid!",
                                          403  => "The machine certificate is not authorised for the publication, or the offer does not take HTTPS pushes!",
                                          404  => "The publication is unknown or expired!",
                                          422  => "The offer takes deltas, but the publication has no valid exchange protocol or an invalid syntax!",
                                          // Written by the client, which says why: the push never reached the
                                          // Mobilithek - no connection, or a certificate of it refused.
                                          0    => $"The push did not reach the Mobilithek: {response.HTTPBodyAsUTF8String}",
                                          _    => $"The Mobilithek answered {code}!"
                                      });

            }
            catch (Exception e)
            {
                result = new MobilithekPushResult(false, null, $"The push failed: {e.Message}");
            }

            try
            {
                OnPush?.Invoke(this, PublicationId, Publication, result);
            }
            catch
            { }

            return result;

        }

        #endregion

        #region (private) WorkAsync()

        private async Task WorkAsync()
        {
            await foreach (var job in work.Reader.ReadAllAsync())
            {
                try
                {
                    await job();
                }
                catch
                { }
            }
        }

        #endregion

        #region (private static) GZip(Content) / ValidateBy(RootCertificates) / ValidateByTheMachine(...)

        private static Byte[] GZip(Byte[] Content)
        {

            using var compressed = new MemoryStream();

            using (var gzip = new GZipStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
                gzip.Write(Content);

            return compressed.ToArray();

        }

        /// <summary>
        /// Check the certificate of the Mobilithek against the given root certificates rather than those of the
        /// operating system: the Mobilithek signs its server certificate itself.
        /// </summary>
        private static RemoteTLSServerCertificateValidationHandler<IHTTPClient> ValidateBy(IReadOnlyList<X509Certificate2> RootCertificates)

            => (sender, certificate, chain, client, policyErrors) => {

                   if (certificate is null)
                       return TLSValidationResult.Failed("The server sent no certificate!");

                   if (policyErrors.HasFlag(SslPolicyErrors.RemoteCertificateNameMismatch))
                       return TLSValidationResult.Failed("The certificate of the server is not for its name!");

                   using var x509Chain = new X509Chain();

                   x509Chain.ChainPolicy.TrustMode          = X509ChainTrustMode.CustomRootTrust;
                   AskOnline(x509Chain.ChainPolicy);
                   x509Chain.ChainPolicy.CustomTrustStore.AddRange(RootCertificates.ToArray());

                   if (chain is not null)
                       foreach (var element in chain.ChainElements)
                           x509Chain.ChainPolicy.ExtraStore.Add(element.Certificate);

                   var isValid = x509Chain.Build(certificate);

                   if (RevokedIn(x509Chain) is String revoked)
                       return TLSValidationResult.Failed($"The certificate of the server is not to be trusted: {revoked} is revoked!");

                   return TLSValidationResult.From(isValid,
                                                   x509Chain.ChainStatus.Select(status => status.StatusInformation));

               };

        /// <summary>
        /// Check the certificate of the Mobilithek against the roots of the operating system, as the handshake did,
        /// and ask whether its chain is revoked, which the handshake does not.
        /// </summary>
        private static TLSValidationResult ValidateByTheMachine(Object             Sender,
                                                                X509Certificate2?  Certificate,
                                                                X509Chain?         Chain,
                                                                IHTTPClient        Client,
                                                                SslPolicyErrors    PolicyErrors)
        {

            if (Certificate is null)
                return TLSValidationResult.Failed("The server sent no certificate!");

            if (PolicyErrors.HasFlag(SslPolicyErrors.RemoteCertificateNameMismatch))
                return TLSValidationResult.Failed("The certificate of the server is not for its name!");

            if (PolicyErrors != SslPolicyErrors.None || Chain is null)
                return TLSValidationResult.Failed($"The certificate of the server is not to be trusted: {PolicyErrors}!");

            var elements = Chain.ChainElements;

            // Nobody to ask about a certificate that is its own root.
            if (elements.Count < 2)
                return TLSValidationResult.Success();

            try
            {

                // Built again against the root the machine's chain ended at, which the machine trusted already.
                using var online = new X509Chain();

                online.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
                online.ChainPolicy.CustomTrustStore.Add(elements[elements.Count - 1].Certificate);

                for (var i = 1; i < elements.Count - 1; i++)
                    online.ChainPolicy.ExtraStore.Add(elements[i].Certificate);

                AskOnline(online.ChainPolicy);

                online.Build(Certificate);

                return RevokedIn(online) is String revoked
                           ? TLSValidationResult.Failed($"The certificate of the server is not to be trusted: {revoked} is revoked!")
                           : TLSValidationResult.Success();

            }
            catch
            {
                // Not asked is not revoked.
                return TLSValidationResult.Success();
            }

        }

        /// <summary>
        /// Ask for revocation online, for at most <see cref="RevocationWait"/>, and hold nothing against a certificate
        /// whose status could not be had.
        /// </summary>
        private static void AskOnline(X509ChainPolicy Policy)
        {

            Policy.RevocationMode       = X509RevocationMode.Online;
            Policy.UrlRetrievalTimeout  = RevocationWait;
            Policy.VerificationFlags   |= X509VerificationFlags.IgnoreEndRevocationUnknown                 |
                                          X509VerificationFlags.IgnoreCertificateAuthorityRevocationUnknown |
                                          X509VerificationFlags.IgnoreRootRevocationUnknown;

        }

        /// <summary>
        /// The first certificate of a chain built online that is revoked, as a sentence names it, or null for none.
        /// </summary>
        private static String? RevokedIn(X509Chain Chain)
        {

            var elements = Chain.ChainElements;

            for (var i = 0; i < elements.Count; i++)
                if (elements[i].ChainElementStatus.Any(status => status.Status.HasFlag(X509ChainStatusFlags.Revoked)))
                    return i == 0
                               ? "its certificate"
                               : $"the certificate of '{elements[i].Certificate.GetNameInfo(X509NameType.SimpleName, false)}' in its chain";

            return null;

        }

        #endregion

        #region DisposeAsync()

        /// <summary>
        /// Stop pushing, after what is waiting.
        /// </summary>
        public async ValueTask DisposeAsync()
        {

            disposed.Cancel();

            if (publisher is not null)
            {
                publisher.OnTablePublication   -= TablePublished;
                publisher.OnStatusPublication  -= StatusPublished;
            }

            work.Writer.TryComplete();

            if (worker is not null)
                await worker;

            await httpClient.DisposeAsync();

            disposed.Dispose();

        }

        #endregion

    }

}
