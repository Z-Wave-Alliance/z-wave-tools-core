// SPDX-License-Identifier: BSD-3-Clause
// SPDX-FileCopyrightText: Z-Wave Alliance <https://z-wavealliance.org>
using System;
using System.Collections.Generic;
using System.Linq;
using ZWave.BasicApplication.Operations;
using ZWave.CommandClasses;
using ZWave.Devices;
using ZWave.Enums;
using ZWave.Layers.Frame;
using ZWave.Security;

namespace ZWave.BasicApplication
{
    /// <summary>
    /// Handles the Wake On Critical Message Notify Command (CC:008D), which is always the outermost encapsulation
    /// layer, outside of S2 (CC:008D.01.00.21.005).
    ///
    /// Incoming:
    /// - The Notify encapsulation is removed before any other layer, so an encapsulated S2 frame is decrypted by
    ///   the SecurityManager afterwards.
    /// - The received frame carries <see cref="SubstituteIncomingFlags.WakeOnCriticalMessage"/> and its severity
    ///   (CustomDataFrame.WakeOnCriticalMessageSeverity), which are passed on to AchData and ExpectDataResult.
    /// - Only a Notify Command whose Payload Length matches the received data is decapsulated. Other spec rules
    ///   (severity, payload length limit, allowed payloads) are left to the higher layers (see below), which can
    ///   still inspect the original frame.
    ///
    /// Spec conformance is up to the higher layers: the manager only applies or removes the Notify Command, so
    /// that test cases can send and inspect invalid frames (negative testing). A supporting node emulation, e.g.
    /// WakeOnCriticalMessageSupport (ZATS), has to follow the rules itself.
    ///
    /// Outgoing:
    /// - A frame is wrapped after all other layers if SubstituteSettings.WakeOnCriticalMessageSeverity is set.
    ///   The manager has no state of its own: the severity is given per action, e.g. clamped per destination.
    /// - S2 nonce synchronization (CC:008D.01.04.11.014; combination E of Table 4.1 "Encapsulation order" in the
    ///   Z-Wave Application Specification): if the sender has no SPAN, only the
    ///   S2 Nonce Get is sent in a Notify Command (see SendDataSecureS2Task and SendDataBridgeSecureS2Task);
    ///   the following S2 Message Encapsulation with the SPAN Extension is sent without it.
    /// - Not wrapped, because the caller can't have meant it:
    ///   - an S2 Message Encapsulation that carries a SPAN Extension (CC:008D.01.04.11.013). The SecurityManager
    ///     creates it with the original substitute settings, besides combination E also when it retransmits a
    ///     frame after an S2 Nonce Report (SOS), e.g. because the receiver lost its SPAN while it was partially
    ///     disabled.
    ///   - a frame that already is a Notify Command (CC:008D.01.00.21.003), e.g. a hand-made one sent while a
    ///     device-wide severity is set. It is sent as it is, so an invalid Notify Command can still be tested.
    ///   - an action without command data, e.g. the MPAN-only answer to an S2 MOS extension.
    /// - S0 frames are never wrapped, which matches CC:008D.01.00.21.006. This is a side effect, not a check:
    ///   the SecurityManager sends them with tasks of their own that don't pass the substitute settings on.
    /// - Anything else is wrapped, even if that is not spec conform, to allow negative testing: payloads other
    ///   than those allowed by CC:008D.01.04.11.012 (e.g. a Basic Set or a Configuration Set), any severity
    ///   value, any payload length (CC:008D.01.00.21.004) and any order of the inner layers. A Notify Command
    ///   sent with S2 can't be recognized inside the encryption, so it ends up as Notify(S2(Notify)).
    ///
    /// Limitation: with the End Device Serial API and the Sample Application, security is handled by the firmware,
    /// which doesn't support Wake On Critical Message yet. Support in the End Device library will follow; until
    /// then only non-secure frames are supported:
    /// - Outgoing: an action sent with a security scheme fails without sending anything, because the firmware
    ///   would encrypt the Notify Command and put it inside S2.
    /// - Incoming: a Notify Command that contains an S0 or S2 encapsulation is not decapsulated, because the
    ///   firmware hasn't seen the security encapsulation and the host can't process it.
    ///
    /// <see cref="SubstituteManagerBase.Suspend"/> disables both directions: received Notify Commands reach the
    /// application unchanged, and the severity of outgoing actions is ignored.
    /// </summary>
    public class WakeOnCriticalMessageManager : SubstituteManagerBase
    {
        private const int NOTIFY_HEADER_LENGTH = 4; // Command Class, Command, Properties1 (Severity), Payload Length

        public WakeOnCriticalMessageManager(NetworkViewPoint network)
            : base(network)
        { }

        protected override SubstituteIncomingFlags GetId()
        {
            return SubstituteIncomingFlags.WakeOnCriticalMessage;
        }

        protected override CustomDataFrame SubstituteIncomingInternal(CustomDataFrame packet, NodeTag destNode, NodeTag srcNode, byte[] cmdData, int lenIndex, out ActionBase additionalAction, out ActionBase completeAction)
        {
            CustomDataFrame ret = packet;
            additionalAction = null;
            completeAction = null;
            // If security is handled by the firmware, it hasn't seen the security encapsulation inside the
            // Notify Command, and the host can't process it. The Notify Command is left for the test case.
            if (IsActive && TryGetNotify(cmdData, out var notify) &&
                !(IsSecurityHandledByFirmware() && IsSecurityEncapsulation(notify.encapsulatedPayload)))
            {
                byte[] encapsulatedPayload = notify.encapsulatedPayload.ToArray();
                byte[] newFrameData = new byte[packet.Data.Length - NOTIFY_HEADER_LENGTH];
                Array.Copy(packet.Data, 0, newFrameData, 0, lenIndex);
                newFrameData[lenIndex] = (byte)encapsulatedPayload.Length;
                Array.Copy(encapsulatedPayload, 0, newFrameData, lenIndex + 1, encapsulatedPayload.Length);
                Array.Copy(packet.Data, lenIndex + 1 + cmdData.Length, newFrameData, lenIndex + 1 + encapsulatedPayload.Length,
                    packet.Data.Length - lenIndex - 1 - cmdData.Length);
                ret = CreateNewFrame(packet, newFrameData);
                ret.WakeOnCriticalMessageSeverity = notify.properties1.severity;
            }
            return ret;
        }

        /// <summary>
        /// Only a Notify Command whose Payload Length matches the received data is decapsulated.
        /// </summary>
        private static bool TryGetNotify(byte[] cmdData,
            out COMMAND_CLASS_WAKE_ON_CRITICAL_MESSAGE.WAKE_ON_CRITICAL_MESSAGE_NOTIFY notify)
        {
            notify = null;
            if (cmdData == null || cmdData.Length < 2 ||
                cmdData[0] != COMMAND_CLASS_WAKE_ON_CRITICAL_MESSAGE.ID ||
                cmdData[1] != COMMAND_CLASS_WAKE_ON_CRITICAL_MESSAGE.WAKE_ON_CRITICAL_MESSAGE_NOTIFY.ID)
            {
                return false;
            }
            notify = cmdData;
            // The generated parser silently truncates or ignores surplus bytes,
            // so check the Payload Length against the received data.
            return notify.payloadLength > 0 &&
                cmdData.Length == NOTIFY_HEADER_LENGTH + notify.payloadLength;
        }

        public override ActionBase SubstituteActionInternal(ApiOperation action)
        {
            ActionBase ret = null;
            if (IsActive && action.SubstituteSettings.WakeOnCriticalMessageSeverity is byte severity)
            {
                byte[] data = GetData(action);
                // Data is null for S2 messages that only carry extensions (e.g. the MPAN answer to MOS).
                // The payload is opaque to the Notify Command, so a single byte is wrapped as well
                // (Payload Length 1..39, CC:008D.01.04.11.005).
                if (data != null && data.Length > 0 && !IsNotify(data) && !HasSpanExtension(data))
                {
                    if (IsEncryptedByFirmware(action))
                    {
                        // Fail instead of silently sending the frame without the Notify Command.
                        return new RejectedOperation(
                            "Wake On Critical Message can't be used with a security scheme on an End Device library yet, " +
                            "because the firmware encrypts the frame and the Notify Command would end up inside S2");
                    }
                    var notify = new COMMAND_CLASS_WAKE_ON_CRITICAL_MESSAGE.WAKE_ON_CRITICAL_MESSAGE_NOTIFY();
                    notify.properties1.severity = severity;
                    notify.payloadLength = (byte)data.Length;
                    notify.encapsulatedPayload = data.ToList();
                    if (SetData(action, notify))
                    {
                        ret = action;
                    }
                }
            }
            return ret;
        }

        /// <summary>
        /// With the End Device Serial API and the Sample Application, the firmware handles security.
        /// </summary>
        private bool IsSecurityHandledByFirmware()
        {
            return _network.Library.IsSerialApiEndDevice() || _network.Library.IsSampleApplication();
        }

        /// <summary>
        /// Frames sent with a security scheme are encrypted by the firmware (see <see cref="IsSecurityHandledByFirmware"/>).
        /// Wrapping them in the host would put the Notify Command inside S2.
        /// </summary>
        private bool IsEncryptedByFirmware(ApiOperation action)
        {
            return IsSecurityHandledByFirmware() &&
                action is SendDataExOperation sendDataEx &&
                sendDataEx.SecurityScheme != SecuritySchemes.NONE;
        }

        /// <summary>
        /// A Notify Command MUST NOT be encapsulated by another Notify Command (CC:008D.01.00.21.003).
        /// </summary>
        private static bool IsNotify(byte[] data)
        {
            return data.Length > 1 &&
                data[0] == COMMAND_CLASS_WAKE_ON_CRITICAL_MESSAGE.ID &&
                data[1] == COMMAND_CLASS_WAKE_ON_CRITICAL_MESSAGE.WAKE_ON_CRITICAL_MESSAGE_NOTIFY.ID;
        }

        /// <summary>
        /// An S2 Message Encapsulation in a Notify Command MUST NOT carry a SPAN Extension
        /// (CC:008D.01.04.11.013), so such a frame is sent without the Notify Command.
        /// </summary>
        private static bool HasSpanExtension(byte[] data)
        {
            if (data.Length < 4 ||
                data[0] != COMMAND_CLASS_SECURITY_2.ID ||
                data[1] != COMMAND_CLASS_SECURITY_2.SECURITY_2_MESSAGE_ENCAPSULATION.ID)
            {
                return false;
            }
            COMMAND_CLASS_SECURITY_2.SECURITY_2_MESSAGE_ENCAPSULATION cmd = data;
            return cmd.properties1.extension == 1 && cmd.vg1 != null &&
                cmd.vg1.Any(x => x.properties1.type == (byte)ExtensionTypes.Span);
        }

        private static bool IsSecurityEncapsulation(IList<byte> payload)
        {
            return payload.Count > 0 &&
                (payload[0] == COMMAND_CLASS_SECURITY_2.ID || payload[0] == COMMAND_CLASS_SECURITY.ID);
        }

        private static byte[] GetData(ApiOperation action)
        {
            switch (action)
            {
                case SendDataOperation sendData:
                    return sendData.Data;
                case SendDataBridgeOperation sendDataBridge:
                    return sendDataBridge.Data;
                case SendDataExOperation sendDataEx:
                    return sendDataEx.Data;
                default:
                    return null;
            }
        }

        private static bool SetData(ApiOperation action, byte[] data)
        {
            switch (action)
            {
                case SendDataOperation sendData:
                    sendData.Data = data;
                    return true;
                case SendDataBridgeOperation sendDataBridge:
                    sendDataBridge.Data = data;
                    return true;
                case SendDataExOperation sendDataEx:
                    sendDataEx.Data = data;
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// Replaces an action that can't be sent as requested, so that it fails without sending anything.
        /// The reason is part of the token name.
        /// </summary>
        private class RejectedOperation : ActionBase
        {
            private readonly string _reason;

            public RejectedOperation(string reason)
                : base(false)
            {
                _reason = reason;
            }

            protected override void CreateInstance()
            { }

            protected override void CreateWorkflow()
            {
                ActionUnits.Add(new StartActionUnit(SetStateFailed, 0));
            }

            public override string AboutMe()
            {
                return _reason;
            }
        }
    }
}
