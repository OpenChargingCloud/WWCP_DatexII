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

using System.Net;
using System.Net.Sockets;
using System.Numerics;
using System.Text;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

using NUnit.Framework;

using org.GraphDefined.Vanaheimr.Aegir;
using org.GraphDefined.Vanaheimr.Illias;
using org.GraphDefined.Vanaheimr.Hermod;
using org.GraphDefined.Vanaheimr.Hermod.HTTP;

using cloud.charging.open.protocols.DatexII.v3.POI3;
using cloud.charging.open.protocols.DatexII.v3.Common;
using cloud.charging.open.protocols.DatexII.v3.WebAPI;
using cloud.charging.open.protocols.WWCP.POI.tests;

using POI = cloud.charging.open.protocols.WWCP.POI;

#endregion

namespace cloud.charging.open.protocols.DatexII.Tests.WebAPI
{

    /// <summary>
    /// Whether a push asks if the certificate of the Mobilithek is revoked: its certificate names a revocation list
    /// served here on the loopback, of a certification authority given as the trusted root certificate.
    /// </summary>
    [TestFixture]
    public class MobilithekCertificateTests
    {

        #region Data

        private const           String                          CertificatePassword  = "mobilithek-test";

        private static readonly DateTimeOffset                  Created  = DateTimeOffset.Parse("2026-01-01T00:00:00Z");
        private static readonly POI.ChargingStationOperator_Id  GEF      = POI.ChargingStationOperator_Id.Parse("DE*GEF");
        private static readonly InternationalIdentifier         Creator  = new (Country.Germany, "DE-NAP-GEF");

        private Lists lists = default!;

        #endregion

        #region SetUp / TearDown

        [SetUp]
        public void StartTheLists()
        {
            lists = new Lists();
        }

        [TearDown]
        public void StopTheLists()
        {
            lists?.Dispose();
        }

        #endregion


        #region (class) Lists

        /// <summary>
        /// Revocation lists over HTTP on the loopback, each at a URL of its own, so that no cache of the machine answers
        /// for another test.
        /// </summary>
        private sealed class Lists : IDisposable
        {

            private readonly TcpListener                           listener;
            private readonly CancellationTokenSource               stop    = new ();
            private readonly ConcurrentDictionary<String, Byte[]>  served  = new ();

            public Int32  Port  { get; }

            public Lists()
            {
                listener  = new TcpListener(System.Net.IPAddress.Loopback, 0);
                listener.Start();
                Port      = ((IPEndPoint) listener.LocalEndpoint).Port;
                _         = Task.Run(Accept);
            }

            public String NewURL()

                => $"http://127.0.0.1:{Port}/{Guid.NewGuid():N}.crl";

            public void Put(String URL, Byte[] List)

                => served[new Uri(URL).AbsolutePath] = List;

            private async Task Accept()
            {
                while (!stop.IsCancellationRequested)
                {

                    TcpClient client;

                    try
                    {
                        client = await listener.AcceptTcpClientAsync(stop.Token);
                    }
                    catch
                    {
                        return;
                    }

                    _ = Task.Run(() => Answer(client));

                }
            }

            private async Task Answer(TcpClient Client)
            {
                using (Client)
                {
                    try
                    {

                        var stream   = Client.GetStream();
                        var request  = new StringBuilder();
                        var buffer   = new Byte[1024];

                        while (!request.ToString().Contains("\r\n\r\n"))
                        {
                            var read = await stream.ReadAsync(buffer, stop.Token);
                            if (read == 0)
                                return;
                            request.Append(Encoding.ASCII.GetString(buffer, 0, read));
                        }

                        var path = request.ToString().Split(' ', 3) is [ _, var target, _ ]
                                       ? new Uri(new Uri("http://127.0.0.1/"), target).AbsolutePath
                                       : "";

                        var body = served.GetValueOrDefault(path);
                        var head = body is null
                                       ? "HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"
                                       : $"HTTP/1.1 200 OK\r\nContent-Type: application/pkix-crl\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n";

                        await stream.WriteAsync(Encoding.ASCII.GetBytes(head), stop.Token);

                        if (body is not null)
                            await stream.WriteAsync(body, stop.Token);

                    }
                    catch
                    { }
                }
            }

            public void Dispose()
            {
                stop.Cancel();
                listener.Stop();
            }

        }

        #endregion

        #region (private static) ANetwork() / Root() / Leaf(Root, List) / ListOf(Root, Revoked) / Eventually(Condition)

        private static POI.RoamingNetwork ANetwork()

            => new POI.RoamingNetwork(POI.RoamingNetwork_Id.Parse("rn1"),
                                      Created:                   Created,
                                      ChargingStationOperators:  [ new POI.ChargingStationOperator(GEF,
                                                                                                   Name:     I18NString.Create(Languages.en, "GraphDefined"),
                                                                                                   Created:  Created) ]).WithKeys();

        private static X509Certificate2 Root()
        {

            using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);

            var request = new CertificateRequest("CN=Mobilithek Test CA", key, HashAlgorithmName.SHA256);

            request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
            request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, true));
            request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));

            return request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));

        }

        /// <summary>
        /// The certificate of the Mobilithek for 127.0.0.1, with its key, naming the root's list at the given URL.
        /// </summary>
        private static X509Certificate2 Leaf(X509Certificate2  Root,
                                            String            List)
        {

            using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);

            var request = new CertificateRequest("CN=127.0.0.1", key, HashAlgorithmName.SHA256);
            var names   = new SubjectAlternativeNameBuilder();

            names.AddIpAddress(System.Net.IPAddress.Loopback);

            request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
            request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
            request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([ new Oid("1.3.6.1.5.5.7.3.1") ], false));
            request.CertificateExtensions.Add(names.Build());
            request.CertificateExtensions.Add(X509AuthorityKeyIdentifierExtension.CreateFromCertificate(Root, true, false));
            request.CertificateExtensions.Add(CertificateRevocationListBuilder.BuildCrlDistributionPointExtension([ List ]));

            using var issued   = request.Create(Root, DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(10), Guid.NewGuid().ToByteArray());
            using var withKey  = issued.CopyWithPrivateKey(key);

            // Through PKCS #12, as the TLS of Windows wants a key it signs with.
            return X509CertificateLoader.LoadPkcs12(withKey.Export(X509ContentType.Pkcs12, CertificatePassword), CertificatePassword);

        }

        private static Byte[] ListOf(X509Certificate2           Root,
                                     params X509Certificate2[]  Revoked)
        {

            var builder = new CertificateRevocationListBuilder();

            foreach (var certificate in Revoked)
                builder.AddEntry(certificate, DateTimeOffset.UtcNow.AddHours(-1), X509RevocationReason.KeyCompromise);

            return builder.Build(Root,
                                 BigInteger.One,
                                 DateTimeOffset.UtcNow.AddDays(1),
                                 HashAlgorithmName.SHA256,
                                 thisUpdate: DateTimeOffset.UtcNow.AddHours(-1));

        }

        private static async Task<Boolean> Eventually(Func<Boolean> Condition)
        {

            var until = DateTime.UtcNow.AddSeconds(20);

            while (DateTime.UtcNow < until)
            {
                if (Condition())
                    return true;
                await Task.Delay(25);
            }

            return Condition();

        }

        #endregion

        #region (private) FirstPushTo(Revoked)

        /// <summary>
        /// The result of the first push to a Mobilithek whose certificate is on the list of its root or not, and what
        /// the Mobilithek received.
        /// </summary>
        private async Task<(MobilithekPushResult Result, Int32 Received)> FirstPushTo(Boolean Revoked)
        {

            using var root  = Root();
            var list        = lists.NewURL();
            using var leaf  = Leaf(root, list);

            lists.Put(list, Revoked ? ListOf(root, leaf) : ListOf(root));

            var received    = 0;

            await using var mobilithek = new HTTPServer(IPAddress:                  IPv4Address.Localhost,
                                                        TCPPort:                    IPPort.Zero,
                                                        ServerCertificateSelector:  (tcpServer, tcpClient) => leaf,
                                                        AutoStart:                  true);

            new HTTPAPI(mobilithek).AddHandler(HTTPPath.Parse("/mobilithek/api/v1.0/publication/{publicationId}"),
                                               HTTPMethod:    HTTPMethod.POST,
                                               HTTPDelegate:  request => {
                                                   Interlocked.Increment(ref received);
                                                   return Task.FromResult(new HTTPResponse.Builder(request) { HTTPStatusCode = HTTPStatusCode.OK }.AsImmutable);
                                               });

            var history  = POI.RoamingNetworkHistory.Start(ANetwork());

            await using var publisher  = new POI3ToDatexIIPublisher(history, Creator, Languages.de);
            await using var pusher     = new MobilithekPushClient(11, 22,
                                                                  TrustedRootCertificates:  [ X509CertificateLoader.LoadCertificate(root.Export(X509ContentType.Cert)) ],
                                                                  PublicationURL:           URL.Parse($"https://127.0.0.1:{mobilithek.TCPPort}/mobilithek/api/v1.0/publication/"),
                                                                  RetryDelay:               TimeSpan.Zero);

            var results  = new List<MobilithekPushResult>();
            pusher.OnPush += (sender, publicationId, publication, result) => { lock (results) results.Add(result); };

            pusher.Attach(publisher);

            await publisher.StartAsync();

            Assert.That(await Eventually(() => { lock (results) return results.Count >= 1; }), Is.True, "Nothing was pushed.");

            lock (results)
                return (results[0], Volatile.Read(ref received));

        }

        #endregion


        #region AMobilithekWhoseCertificateIsNotRevokedIsPushedTo()

        /// <summary>
        /// Its root given, and its certificate not on the list: pushed to.
        /// </summary>
        [Test]
        public async Task AMobilithekWhoseCertificateIsNotRevokedIsPushedTo()
        {

            var (result, received) = await FirstPushTo(Revoked: false);

            Assert.Multiple(() => {
                Assert.That(result.IsSuccess,  Is.True, result.Description);
                Assert.That(received,          Is.GreaterThanOrEqualTo(1));
            });

        }

        #endregion

        #region AMobilithekWhoseCertificateIsRevokedIsNotPushedTo()

        /// <summary>
        /// Its root given, and its certificate on the list of that root: not pushed to, whoever vouches for it.
        /// </summary>
        [Test]
        public async Task AMobilithekWhoseCertificateIsRevokedIsNotPushedTo()
        {

            var (result, received) = await FirstPushTo(Revoked: true);

            Assert.Multiple(() => {
                Assert.That(result.IsSuccess,    Is.False);
                Assert.That(result.Description,  Does.Contain("revoked"));
                Assert.That(received,            Is.Zero, "The Mobilithek was pushed to although its certificate is revoked.");
            });

        }

        #endregion

    }

}
