// SPDX-License-Identifier: BSD-3-Clause
// SPDX-FileCopyrightText: Z-Wave Alliance <https://z-wavealliance.org>
using System.IO;
using System.Text;
using NUnit.Framework;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.OpenSsl;
using Org.BouncyCastle.Security;
using Renci.SshNet;

namespace ZWaveTests
{
    /// <summary>
    /// Runs the two code paths of SSH.NET that load a separate assembly on .NET Framework: AES-GCM comes from
    /// Microsoft.Bcl.Cryptography and the private key parser uses System.Formats.Asn1. SSH.NET is compiled against
    /// fixed versions of both, and their assembly versions change with every patch release. A package version that
    /// the host cannot bind to therefore does not fail the build, it fails with a FileLoadException when the code
    /// path is first used, which is what these tests guard against. No SSH server is needed.
    /// </summary>
    [TestFixture]
    public class SshNetRuntimeDependencyTests
    {
        private const int AuthenticationTagLength = 16;

        [Test]
        public void AesGcmCipher_Encrypt_ReturnsPacketWithAuthenticationTag()
        {
            // Arrange
            var connectionInfo = new ConnectionInfo("localhost", "user", new PasswordAuthenticationMethod("user", "password"));
            var cipher = connectionInfo.Encryptions["aes256-gcm@openssh.com"].Cipher(new byte[32], new byte[12]);
            // The 4-byte packet length field, which is authenticated only, and two cipher blocks.
            var packet = new byte[4 + 32];

            // Act
            byte[] encrypted = cipher.Encrypt(packet);

            // Assert
            Assert.AreEqual(packet.Length + AuthenticationTagLength, encrypted.Length);
        }

        [Test]
        public void PrivateKeyFile_RsaPemKey_IsParsed()
        {
            // Arrange: The key is generated here, so that no private key is stored in the repository.
            var generator = new RsaKeyPairGenerator();
            generator.Init(new KeyGenerationParameters(new SecureRandom(), 2048));
            AsymmetricCipherKeyPair keyPair = generator.GenerateKeyPair();
            var pem = new StringWriter();
            new PemWriter(pem).WriteObject(keyPair.Private);

            // Act
            using (var keyFile = new PrivateKeyFile(new MemoryStream(Encoding.ASCII.GetBytes(pem.ToString()))))
            {
                // Assert
                Assert.IsNotEmpty(keyFile.HostKeyAlgorithms);
            }
        }
    }
}
