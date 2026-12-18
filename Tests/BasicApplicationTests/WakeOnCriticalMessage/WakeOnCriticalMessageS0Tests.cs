// SPDX-License-Identifier: BSD-3-Clause
// SPDX-FileCopyrightText: Z-Wave Alliance <https://z-wavealliance.org>
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using ZWave;
using ZWave.BasicApplication;
using ZWave.BasicApplication.Enums;
using ZWave.BasicApplication.Operations;
using ZWave.BasicApplication.Security;
using ZWave.CommandClasses;
using ZWave.Configuration;
using ZWave.Devices;
using ZWave.Enums;

namespace BasicApplicationTests.WakeOnCriticalMessage
{
    /// <summary>
    /// Controller Serial API with S0 only: a Notify Command MUST NOT be sent with S0 (CC:008D.01.00.21.006).
    /// </summary>
    [TestFixture]
    public class WakeOnCriticalMessageS0Tests : TestBase
    {
        private const byte SEVERITY = 3;
        private readonly List<byte[]> _sentByFirst = new List<byte[]>();

        private static readonly byte[] TEST_SECRET_KEY = new byte[]
        {
            0x77, 0x07, 0x6d, 0x0a, 0x73, 0x18, 0xa5, 0x7d, 0x3c, 0x16, 0xc1, 0x72, 0x51, 0xb2, 0x66, 0x45,
            0xdf, 0x4c, 0x2f, 0x87, 0xeb, 0xc0, 0x99, 0x2a, 0xb1, 0x77, 0xfb, 0xa5, 0x1d, 0xb9, 0x2c, 0x2a
        };

        [SetUp]
        public void SetUp()
        {
            _transport.SetUpModulesNetwork(_ctrlFirst.SessionId, _ctrlSecond.SessionId);
            _ctrlFirst.MemoryGetId();
            _ctrlSecond.MemoryGetId();

            SetUpS0(_ctrlFirst, NODE_ID_2);
            SetUpS0(_ctrlSecond, NODE_ID_1);
            _ctrlFirst.SessionClient.AddSubstituteManager(new WakeOnCriticalMessageManager(_ctrlFirst.Network));
            _ctrlSecond.SessionClient.AddSubstituteManager(new WakeOnCriticalMessageManager(_ctrlSecond.Network));

            _sentByFirst.Clear();
            _app.FrameLayer.FrameTransmitted += (sender, e) =>
            {
                lock (_sentByFirst)
                {
                    if (e.Value.SessionId == _ctrlFirst.SessionId && e.Value.Data.Length > 4 &&
                        e.Value.Data[1] == (byte)CommandTypes.CmdZWaveSendData)
                    {
                        _sentByFirst.Add(e.Value.Data.Skip(4).Take(e.Value.Data[3]).ToArray());
                    }
                }
            };
        }

        private void SetUpS0(ZWave.BasicApplication.Devices.Controller ctrl, NodeTag peer)
        {
            var sm = new SecurityManager(ctrl.Network,
                new[]
                {
                    null, null, null, null, null, null, null, new NetworkKey(NKEY1_S0)
                },
                TEST_SECRET_KEY);
            ctrl.SessionClient.AddSubstituteManager(sm);
            ctrl.Network.IsEnabledS0 = true;
            ctrl.Network.SetSecuritySchemes(peer, SecuritySchemeSet.S0);
            ctrl.SessionClient.ExecuteAsync(sm.CreateSecurityReportTask());
        }

        [Test]
        public void SendData_Severity_S0FramesSentWithoutNotifyAndReceiverDecryptsData()
        {
            // Arrange.
            byte[] primaryCmd = CreateDataAsBasicSet();
            var expectToken = _ctrlSecond.ExpectData(NODE_ID_1, primaryCmd, EXPECT_TIMEOUT, null);

            // Act.
            _ctrlFirst.SendData(NODE_ID_2, primaryCmd, TXO, new SubstituteSettings { WakeOnCriticalMessageSeverity = SEVERITY });
            var expectRes = (ExpectDataResult)expectToken.WaitCompletedSignal();

            // Assert.
            Assert.IsTrue(expectRes);
            Assert.IsTrue(expectRes.Command.SequenceEqual(primaryCmd));
            lock (_sentByFirst)
            {
                Assert.IsTrue(_sentByFirst.Count > 0);
                Assert.IsTrue(_sentByFirst.All(x => x[0] == COMMAND_CLASS_SECURITY.ID),
                    "Only S0 frames without Notify Command expected");
            }
            Assert.IsFalse(expectRes.SubstituteIncomingFlags.HasFlag(SubstituteIncomingFlags.WakeOnCriticalMessage));
            Assert.IsNull(expectRes.WakeOnCriticalMessageSeverity);
        }
    }
}
