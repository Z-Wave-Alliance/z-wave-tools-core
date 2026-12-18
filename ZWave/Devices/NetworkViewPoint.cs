// SPDX-License-Identifier: BSD-3-Clause
// SPDX-FileCopyrightText: Silicon Laboratories Inc. <https://www.silabs.com>
// SPDX-FileCopyrightText: Z-Wave Alliance <https://z-wavealliance.org>
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Utils;
using ZWave.CommandClasses;
using ZWave.Enums;

namespace ZWave.Devices
{
    public class NetworkViewPoint
    {
        private NodeViewPointCollection Nodes { get; set; }
        private readonly Action<string> _propertyChanged;
        public NetworkViewPoint(Action<string> propertyChanged, bool isZipGateway = false, bool preInitNodes = true)
            : this(preInitNodes)
        {
            _propertyChanged = propertyChanged;
            IsZipGateway = isZipGateway;
        }

        public NetworkViewPoint(bool preInitNodes = true)
        {
            Nodes = new NodeViewPointCollection(MAX_NODES, MAX_ENDPOINTS, preInitNodes);
            IsEnabledS0 = true;
            IsEnabledS2_ACCESS = true;
            IsEnabledS2_AUTHENTICATED = true;
            IsEnabledS2_UNAUTHENTICATED = true;
        }

        // Do not remove default .ctor - it's needed for integration tests!
        public NetworkViewPoint() : this(true)
        {
        }

        public const int MAX_NODES = 0x0FFF;//1024 + 256; // 12 bit LR nodeIds + 8 bit nodeIds
        public const int MAX_ENDPOINTS = 128;
        private const byte EXTENDED_COMMAND_CLASS_MIN = 0xF1;
        private List<byte[]> _ownSecureCommandClasses;

        /// <summary>
        /// The identifiers in a Command Class list: One byte each, or two bytes for an extended Command Class, whose first byte
        /// is in the range 0xF1..0xFF.
        /// </summary>
        private static List<byte[]> SplitCommandClasses(byte[] commandClasses)
        {
            var ret = new List<byte[]>();
            for (int i = 0; i < commandClasses.Length; i++)
            {
                if (commandClasses[i] >= EXTENDED_COMMAND_CLASS_MIN && i + 1 < commandClasses.Length)
                {
                    ret.Add(new byte[] { commandClasses[i], commandClasses[i + 1] });
                    i++;
                }
                else
                {
                    ret.Add(new byte[] { commandClasses[i] });
                }
            }

            return ret;
        }

        private static bool IsCommandClassMark(byte[] commandClass)
        {
            return commandClass.Length == 1 && commandClass[0] == COMMAND_CLASS_MARK.ID;
        }

        /// <summary>
        /// Whether the own node supports the Command Class securely, given by its identifier of one byte, or of two bytes for an
        /// extended Command Class. Without a list set with <see cref="SetSecureCommandClasses(byte[])"/> that is every Command
        /// Class, with one only the ones in the list. The <see cref="AlwaysNifCommandClasses"/> and the Security 0 Command
        /// Class, which is never in the S0/S2 Commands Supported Report, are not supported securely in both cases, and neither
        /// is the Command Class mark, which is no Command Class.
        /// </summary>
        private bool IsOwnSecureCommandClass(params byte[] commandClass)
        {
            if (commandClass.Length == 1 && (AlwaysNifCommandClasses.Contains(commandClass[0])
                || commandClass[0] == COMMAND_CLASS_SECURITY.ID || commandClass[0] == COMMAND_CLASS_MARK.ID))
            {
                return false;
            }

            return _ownSecureCommandClasses == null || _ownSecureCommandClasses.Any(x => x.SequenceEqual(commandClass));
        }

        /// <summary>
        /// The Command Classes the specification defines as always supported non-securely, so a supporting node advertises them
        /// in its NIF regardless of the inclusion status and the security bootstrapping outcome: Z-Wave Plus Info
        /// [CC:005E.02.00.21.001], Security 2 [CC:009F.01.00.21.008], Supervision [CC:006C.01.00.21.001], Transport Service
        /// [CC:0055.02.00.21.003], CRC-16 Encapsulation [CC:0056.01.00.21.001], Multi Command [CC:008F.01.00.21.005],
        /// Application Status, Time [CC:008A.01.00.21.001], Inclusion Controller [CC:0074.01.00.21.002] and Wake On Critical
        /// Message [CC:008D.01.00.21.001].
        /// </summary>
        public static readonly byte[] AlwaysNifCommandClasses = new byte[]
        {
            COMMAND_CLASS_ZWAVEPLUS_INFO.ID,
            COMMAND_CLASS_SECURITY_2.ID,
            COMMAND_CLASS_SUPERVISION.ID,
            COMMAND_CLASS_TRANSPORT_SERVICE.ID,
            COMMAND_CLASS_CRC_16_ENCAP.ID,
            COMMAND_CLASS_MULTI_CMD.ID,
            COMMAND_CLASS_APPLICATION_STATUS.ID,
            COMMAND_CLASS_TIME.ID,
            COMMAND_CLASS_INCLUSION_CONTROLLER.ID,
            COMMAND_CLASS_WAKE_ON_CRITICAL_MESSAGE.ID
        };

        public static byte[] HighSecureCommandClasses = new byte[] // According to SDS13548
        {
            COMMAND_CLASS_ZWAVEPLUS_INFO_V2.ID,
            COMMAND_CLASS_SECURITY.ID,
            COMMAND_CLASS_SECURITY_2.ID,
            COMMAND_CLASS_BASIC_V2.ID,
            COMMAND_CLASS_SUPERVISION.ID,
            COMMAND_CLASS_INCLUSION_CONTROLLER.ID,
            COMMAND_CLASS_CRC_16_ENCAP.ID,
            COMMAND_CLASS_APPLICATION_STATUS.ID
        };

        public bool CheckIfSupportSecurityCC { get; set; }
        public NodeIdBaseTypes NodeIdBaseType { get; set; }
        public bool IsNodeIdBaseTypeLR { get { return NodeIdBaseType == NodeIdBaseTypes.Base2; } }

        private NodeTag _nodeTag;
        public NodeTag NodeTag
        {
            get { return _nodeTag; }
            set
            {
                if (_nodeTag != value)
                {
                    ResetAndSelfRestore(_nodeTag, value);
                    _nodeTag = value;
                    Nodes[_nodeTag].IsZipGateway = IsZipGateway;
                    SetEnabledSecuritySchemes();
                    Notify("Id");
                }
            }
        }

        private byte[] _homeId = new byte[4];
        public byte[] HomeId
        {
            get { return _homeId; }
            set
            {
                _homeId[0] = 0;
                _homeId[1] = 0;
                _homeId[2] = 0;
                _homeId[3] = 0;
                for (int i = 0; i < 4; i++)
                {
                    if (value != null && value.Length > i)
                    {
                        _homeId[i] = value[i];
                    }
                }
                Notify("HomeId");
            }
        }

        public void SetFailed(NodeTag node, bool value)
        {
            Nodes[node].IsFailed = value;
        }

        public virtual bool IsFailed(NodeTag node)
        {
            return Nodes[node].IsFailed;
        }

        public void SetVirtual(NodeTag node, bool value)
        {
            Nodes[node].IsVirtual = value;
        }

        public virtual bool IsVirtual(NodeTag node)
        {
            return Nodes[node].IsVirtual;
        }

        /// <summary>
        /// Is Node can support Long Range
        /// </summary>
        /// <param name="node">Node</param>
        /// <returns>is supported LR</returns>
        public virtual bool IsLongRange(NodeTag node)
        {
            return (Nodes[node].NodeInfo.IsEmpty && node.Id > 255) || Nodes[node].IsLongRange;
        }

        public virtual bool IsLongRangeEnabled(NodeTag node)
        {
            return (!Nodes[node].NodeInfo.IsEmpty && Nodes[node].NodeInfo.LongRange > 0) || node.Id > 255;
        }

        public bool IsEndDeviceApi(NodeTag node)
        {
            return Nodes[node].IsEndDeviceApi;
        }

        public bool IsDeviceListening(NodeTag node)
        {
            return Nodes[node].IsForcedListening || Nodes[node].IsListening || Nodes[node].IsFlirs250ms || Nodes[node].IsFlirs1000ms;
        }

        public virtual bool IsListening(NodeTag node)
        {
            return Nodes[node].IsListening;
        }

        public bool IsForcedListening(NodeTag node)
        {
            return Nodes[node].IsForcedListening;
        }

        public void SetForcedListening(NodeTag node, bool value)
        {
            Nodes[node].IsForcedListening = value;
        }

        public bool IsFlirs(NodeTag node)
        {
            return Nodes[node].IsFlirs;
        }

        public bool IsFlirs(byte nodeId)
        {
            return Nodes[nodeId].IsFlirs;
        }

        private ushort _sucNodeId;
        public ushort SucNodeId
        {
            get { return _sucNodeId; }
            set
            {
                _sucNodeId = value;
                Notify("SucNodeId");
            }
        }

        private byte _serialApiCapability;
        public byte SerialApiCapability
        {
            get { return _serialApiCapability; }
            set
            {
                _serialApiCapability = value;
                Notify("SerialApiCapability");
            }
        }

        public void Notify(string name)
        {
            _propertyChanged?.Invoke(name);
        }

        public void SetWakeupInterval(NodeTag node, bool value)
        {
            Nodes[node.Id].WakeupInterval = value;
        }

        public void SetWakeupIntervalValue(NodeTag node, int value)
        {
            Nodes[node.Id].WakeupIntervalValue = value;
        }

        public void SetWakeupInterval(byte nodeId, bool value)
        {
            Nodes[nodeId].WakeupInterval = value;
        }

        public bool GetWakeupInterval(NodeTag node)
        {
            return Nodes[node.Id].WakeupInterval;
        }

        public int GetWakeupIntervalValue(NodeTag node)
        {
            return GetWakeupInterval(node) ? Nodes[node.Id].WakeupIntervalValue : -1;
        }

        public bool GetWakeupInterval(byte nodeId)
        {
            return Nodes[nodeId].WakeupInterval;
        }

        public void SetRoleType(RoleTypes roleType)
        {
            SetRoleType(NodeTag, roleType);
        }
        public void SetRoleType(NodeTag node, RoleTypes roleType)
        {
            Nodes[node].RoleType = roleType;
        }

        public virtual RoleTypes GetRoleType()
        {
            return GetRoleType(NodeTag);
        }
        public virtual RoleTypes GetRoleType(NodeTag node)
        {
            return Nodes[node].RoleType;
        }

        public virtual NodeTypes GetNodeType()
        {
            return GetNodeType(NodeTag);
        }
        public virtual NodeTypes GetNodeType(NodeTag node)
        {
            return Nodes[NodeTag].NodeType;
        }

        public void SetNodeType(NodeTypes nodeType)
        {
            SetNodeType(NodeTag, nodeType);
        }

        public void SetNodeType(NodeTag node, NodeTypes nodeType)
        {
            Nodes[node].NodeType = nodeType;
        }

        private void Reset()
        {
            Nodes.Reset();
        }

        private void ResetAndSelfRestore(NodeTag fromNode, NodeTag toNode)
        {
            var nInfo = GetNodeInfo(fromNode);
            var cmdClasses = GetCommandClasses(fromNode);
            var rt = GetRoleType(fromNode);
            var nt = GetNodeType(fromNode);
            Reset();
            SetNodeInfo(toNode, nInfo);
            SetCommandClasses(toNode, cmdClasses);
            SetRoleType(toNode, rt);
            SetNodeType(toNode, nt);
        }

        public void ResetAndEnableAndSelfRestore()
        {
            ResetAndSelfRestore(NodeTag, NodeTag);
            SetEnabledSecuritySchemes();
        }

        public void SetEnabledSecuritySchemes()
        {
            List<SecuritySchemes> tmp = new List<SecuritySchemes>();
            if (IsEnabledS0)
            {
                tmp.Add(SecuritySchemes.S0);
            }
            if (IsEnabledS2_UNAUTHENTICATED)
            {
                tmp.Add(SecuritySchemes.S2_UNAUTHENTICATED);
            }
            if (IsEnabledS2_AUTHENTICATED)
            {
                tmp.Add(SecuritySchemes.S2_AUTHENTICATED);
            }
            if (IsEnabledS2_ACCESS)
            {
                tmp.Add(SecuritySchemes.S2_ACCESS);
            }
            SetSecuritySchemes(tmp.ToArray());
        }

        public void SetCurrentSecurityScheme(NodeTag node, SecuritySchemes scheme)
        {
            Nodes[node.Id].SetCurrentSecurityScheme(scheme);
        }

        public void SetCurrentSecurityScheme(byte nodeId, SecuritySchemes scheme)
        {
            Nodes[nodeId].SetCurrentSecurityScheme(scheme);
        }

        public void ResetCurrentSecurityScheme(NodeTag node)
        {
            Nodes[node.Id].ResetCurrentSecurityScheme();
        }

        public void ResetCurrentSecurityScheme(byte nodeId)
        {
            Nodes[nodeId].ResetCurrentSecurityScheme();
        }

        public void ResetCurrentSecurityScheme()
        {
            Nodes.ResetCurrentSecurityScheme();
        }

        public bool IsSecuritySchemesSpecified(NodeTag node)
        {
            return Nodes[node].SecuritySchemesSpecified;
        }

        public bool HasSecurityScheme(NodeTag node, SecuritySchemes[] schemes)
        {
            return HasSecurityScheme(node.Id, schemes);
        }

        public bool HasSecurityScheme(ushort nodeId, SecuritySchemes[] schemes)
        {
            bool ret = false;
            if (schemes != null)
            {
                foreach (var scheme in schemes)
                {
                    if (HasSecurityScheme(nodeId, scheme))
                    {
                        ret = true;
                        break;
                    }
                }
            }
            return ret;
        }

        public bool HasSecurityScheme(SecuritySchemes[] schemes)
        {
            return HasSecurityScheme(NodeTag, schemes);
        }

        public bool HasSecurityScheme(SecuritySchemes scheme)
        {
            return HasSecurityScheme(NodeTag, scheme);
        }

        public bool HasSecurityScheme(NodeTag node, SecuritySchemes scheme)
        {
            return HasSecurityScheme(node.Id, scheme);
        }

        public bool HasSecurityScheme(ushort nodeId, SecuritySchemes scheme)
        {
            bool ret =
                IsSecuritySchemeEnabled(scheme) &&
                Nodes[NodeTag].HasSecurityScheme(scheme) &&
                Nodes[nodeId].HasSecurityScheme(scheme);
            return ret;
        }

        public void ResetSecuritySchemes()
        {
            Nodes.ResetSecuritySchemes();
        }

        public void ResetSecuritySchemes(NodeTag node)
        {
            Nodes[node].ResetSecuritySchemes();
        }

        public void SetCommandClasses(byte[] cmdClasses)
        {
            SetCommandClasses(NodeTag, cmdClasses);
        }

        public void SetCommandClasses(NodeTag node, byte[] cmdClasses)
        {
            if (Nodes[node] != null)
            {
                Nodes[node].SetCommandClasses(cmdClasses);
            }
        }

        public void SetSecuritySchemesSpecified(NodeTag node)
        {
            Nodes[node].SecuritySchemesSpecified = true;
        }

        public void SetNodeInfo(NodeInfo nodeInfo)
        {
            SetNodeInfo(NodeTag, nodeInfo);
        }

        public void SetNodeInfo(NodeTag node, NodeInfo nodeInfo)
        {
            if (Nodes[node] != null)
            {
                Nodes[node].NodeInfo = nodeInfo;
            }
        }

        public void SetNodeInfo(NodeTag node, byte generic, byte specific)
        {
            var parentNodeInfo = Nodes[node.Parent].NodeInfo;
            Nodes[node].NodeInfo = NodeInfo.
                UpdateTo(Nodes[node].NodeInfo, parentNodeInfo.Basic, generic, specific);
        }

        public void SetNodeInfo(NodeTag node, byte basic, byte generic, byte specific)
        {
            Nodes[node].NodeInfo = NodeInfo.UpdateTo(Nodes[node].NodeInfo, basic, generic, specific);
        }

        public void SetSecuritySchemes(SecuritySchemes[] schemes)
        {
            SetSecuritySchemes(NodeTag, schemes);
        }

        public void SetSecuritySchemes(NodeTag node, SecuritySchemes[] schemes)
        {
            SetSecuritySchemes(node.Id, schemes);
        }

        public void SetSecuritySchemes(ushort nodeId, SecuritySchemes[] schemes)
        {
            Nodes[nodeId]?.SetSecuritySchemes(schemes);
            if (!schemes.IsNullOrEmpty() && IsZipGateway)
            {
                _isEnabledS2_ACCESS = schemes.Contains(SecuritySchemes.S2_ACCESS);
                _isEnabledS2_AUTHENTICATED = schemes.Contains(SecuritySchemes.S2_AUTHENTICATED);
                _isEnabledS2_UNAUTHENTICATED = schemes.Contains(SecuritySchemes.S2_UNAUTHENTICATED);
                _isEnabledS0 = schemes.Contains(SecuritySchemes.S0);
            }
        }

        public virtual byte[] GetSecureCommandClasses()
        {
            return GetSecureCommandClasses(NodeTag);
        }

        /// <summary>
        /// The given Command Classes the own node supports securely if <paramref name="securePart"/> is true,
        /// otherwise the ones that are not; null if <paramref name="commandClasses"/> is null. The Command Class mark and the
        /// controlled Command Classes behind it are never in the secure part, because the S2 Commands Supported Report must not
        /// advertise controlled Command Classes [CC:009F.01.0E.11.003]. The two bytes of an extended Command Class stay
        /// together.
        /// </summary>
        public byte[] GetSecureFilteredCommandClasses(byte[] commandClasses, bool securePart)
        {
            if (commandClasses != null)
            {
                List<byte[]> all = SplitCommandClasses(commandClasses);
                List<byte[]> supported = all.TakeWhile(x => !IsCommandClassMark(x)).ToList();
                if (securePart)
                {
                    // A list set by the application keeps its order.
                    IEnumerable<byte[]> candidates = _ownSecureCommandClasses?.Where(x => supported.Any(y => y.SequenceEqual(x))) ?? supported;
                    return candidates.Where(x => IsOwnSecureCommandClass(x)).SelectMany(x => x).ToArray();
                }
                else
                {
                    IEnumerable<byte[]> markAndControlled = all.Skip(supported.Count);
                    return supported.Where(x => !IsOwnSecureCommandClass(x)).Concat(markAndControlled).SelectMany(x => x).ToArray();
                }
            }
            else
            {
                return null;
            }
        }

        /// <summary>
        /// The securely supported Command Classes of a node. For the own node they are its configured Command Classes that it
        /// supports securely.
        /// </summary>
        public virtual byte[] GetSecureCommandClasses(NodeTag node)
        {
            if (!IsZipGateway && node == NodeTag)
            {
                return GetSecureFilteredCommandClasses(GetCommandClasses(node), true);
            }
            else
            {
                return Nodes[node].GetSecureCommandClasses();
            }
        }

        public virtual NodeInfo GetNodeInfo()
        {
            return GetNodeInfo(NodeTag);
        }

        public virtual NodeInfo GetNodeInfo(NodeTag node)
        {
            return Nodes[node] != null ? Nodes[node].NodeInfo : new NodeInfo();
        }

        public SecuritySchemes[] GetSecuritySchemes()
        {
            return GetSecuritySchemes(NodeTag);
        }

        public SecuritySchemes[] GetSecuritySchemes(NodeTag node)
        {
            return GetSecuritySchemes(node.Id);
        }

        public SecuritySchemes[] GetSecuritySchemes(ushort nodeId)
        {
            if (_isEnabledS0 || _isEnabledS2_UNAUTHENTICATED || _isEnabledS2_AUTHENTICATED || _isEnabledS2_ACCESS)
            {
                var enabledSchemes = new List<SecuritySchemes>();
                var schemes = Nodes[nodeId].GetSecuritySchemes();
                if (schemes != null)
                {
                    foreach (var scheme in schemes)
                    {
                        if (IsSecuritySchemeEnabled(scheme))
                        {
                            enabledSchemes.Add(scheme);
                        }
                    }
                    return enabledSchemes.ToArray();
                }
                else
                {
                    return null;
                }
            }
            else
            {
                return null;
            }
        }

        public SecuritySchemes GetHighestSecurityScheme()
        {
            return GetHighestSecurityScheme(NodeTag);
        }

        public SecuritySchemes GetHighestSecurityScheme(NodeTag node)
        {
            return GetHighestSecurityScheme(node.Id);
        }

        public SecuritySchemes GetHighestSecurityScheme(ushort nodeId)
        {
            SecuritySchemes[] securitySchemes = GetSecuritySchemes(nodeId);

            SecuritySchemes highScheme = SecuritySchemes.NONE;
            if (securitySchemes != null)
            {
                if (securitySchemes.Contains(SecuritySchemes.S2_ACCESS))
                {
                    highScheme = SecuritySchemes.S2_ACCESS;
                }
                else if (securitySchemes.Contains(SecuritySchemes.S2_AUTHENTICATED))
                {
                    highScheme = SecuritySchemes.S2_AUTHENTICATED;
                }
                else if (securitySchemes.Contains(SecuritySchemes.S2_UNAUTHENTICATED))
                {
                    highScheme = SecuritySchemes.S2_UNAUTHENTICATED;
                }
                else if (securitySchemes.Contains(SecuritySchemes.S0))
                {
                    highScheme = SecuritySchemes.S0;
                }
            }
            return highScheme;
        }

        public SecuritySchemes GetCurrentOrSwitchToHighestSecurityScheme(NodeTag node)
        {
            return Nodes[node.Id].GetCurrentOrSwitchToHighestSecurityScheme(GetSecuritySchemes());
        }

        public SecuritySchemes GetCurrentOrSwitchToHighestSecurityScheme(byte nodeId)
        {
            return Nodes[nodeId].GetCurrentOrSwitchToHighestSecurityScheme(GetSecuritySchemes());
        }

        public bool HasSecureCommandClass(byte cmdClass)
        {
            return HasSecureCommandClass(NodeTag, cmdClass);
        }

        public bool HasSecureCommandClass(NodeTag node, byte cmdClass)
        {
            if (Nodes[node.Id].GetSecuritySchemes() == null)
            {
                return false;
            }
            else
            {
                if (node == NodeTag)
                {
                    return IsOwnSecureCommandClass(cmdClass);
                }
                else
                {
                    return Nodes[node].HasSecureCommandClass(cmdClass);
                }
            }
        }

        /// <summary>
        /// Whether the own node supports its securely supported Command Classes in its current state: Not as an Access Control
        /// end device whose highest granted Security Class is neither S2 Access Control nor S0 [DT:00.21.000C.1], which includes
        /// the time without a key [DT:00.21.000D.1]. Any other node supports them, without a key non-securely.
        /// </summary>
        public bool SupportsSecureCommandClasses()
        {
            if (!_isAccessEndDevice)
            {
                return true;
            }
            SecuritySchemes highestScheme = GetHighestSecurityScheme();
            return highestScheme == SecuritySchemes.S2_ACCESS || highestScheme == SecuritySchemes.S0;
        }

        /// <summary>
        /// The securely supported Command Classes the own node supports in its current state, see
        /// <see cref="SupportsSecureCommandClasses"/>: <see cref="GetSecureCommandClasses()"/> or none.
        /// </summary>
        public byte[] GetSupportedSecureCommandClasses()
        {
            return SupportsSecureCommandClasses() ? GetSecureCommandClasses() : new byte[0];
        }

        /// <summary>
        /// Whether <see cref="GetNifCommandClasses"/> contains the Command Class; false while the own Command Classes are not set.
        /// </summary>
        public bool HasNifCommandClass(byte cmdClass)
        {
            byte[] nifCommandClasses = GetNifCommandClasses();
            return nifCommandClasses != null && nifCommandClasses.Contains(cmdClass);
        }

        public virtual bool HasCommandClass(byte cmdClass)
        {
            return HasCommandClass(NodeTag, cmdClass);
        }

        public virtual bool HasCommandClass(NodeTag node, byte cmdClass)
        {
            // There is no need to check secure command classes for controller itself 
            if (node.Id == NodeTag.Id)
            {
                return Nodes[node].HasCommandClass(cmdClass);
            }
            else
            {
                return Nodes[node].HasCommandClass(cmdClass) || HasSecureCommandClass(node, cmdClass);
            }
        }

        private InclusionStates _nifInclusionState = InclusionStates.NotIncluded;
        private bool _isAccessEndDevice;

        /// <summary>
        /// The inclusion state set with <see cref="SetNifInclusionState"/>; <see cref="InclusionStates.NotIncluded"/> until set.
        /// </summary>
        public InclusionStates NifInclusionState
        {
            get { return _nifInclusionState; }
        }

        /// <summary>
        /// Sets <see cref="NifInclusionState"/> and whether the own node is an Access Control end device, the inputs of
        /// <see cref="GetNifCommandClasses"/>.
        /// </summary>
        /// <param name="isAccessEndDevice">
        /// Whether the own node is an end device (supporting Device Type) requesting the S2 Access Control Security Class.
        /// </param>
        public void SetNifInclusionState(InclusionStates state, bool isAccessEndDevice)
        {
            _nifInclusionState = state;
            _isAccessEndDevice = isAccessEndDevice;
        }

        /// <summary>
        /// Sets <see cref="NifInclusionState"/> from the own NodeId and S0/S2 keys: No NodeId means
        /// <see cref="InclusionStates.NotIncluded"/>, no key <see cref="InclusionStates.IncludedNonSecurely"/>, a key
        /// <see cref="InclusionStates.IncludedSecurely"/>. Not for a node in Learn Mode, which keeps its old NodeId and keys
        /// until the inclusion completes.
        /// </summary>
        /// <param name="isAccessEndDevice">See <see cref="SetNifInclusionState"/>.</param>
        public void SetNifInclusionStateByKeys(bool isAccessEndDevice)
        {
            InclusionStates state = NodeTag.Id == 0 ? InclusionStates.NotIncluded
                : HasSecurityScheme(SecuritySchemeSet.ALL) ? InclusionStates.IncludedSecurely
                : InclusionStates.IncludedNonSecurely;
            SetNifInclusionState(state, isAccessEndDevice);
        }

        /// <summary>
        /// The Command Classes the own node advertises in its NIF in <see cref="NifInclusionState"/>, see
        /// <see cref="GetNifCommandClasses(InclusionStates)"/>.
        /// </summary>
        public byte[] GetNifCommandClasses()
        {
            return GetNifCommandClasses(_nifInclusionState);
        }

        /// <summary>
        /// The Command Classes the own node advertises in its NIF in the given inclusion state: Only the non-securely
        /// supported ones (<see cref="GetNonSecureCommandClasses"/>) when included securely [CC:009F.01.00.21.00B], or in
        /// every state as an Access Control end device, which must not support the others without a key [DT:00.21.000D.1] and
        /// may leave them out before its inclusion [CC:0000.00.00.11.00C]; otherwise all configured ones [DT:00.21.0004.1].
        /// An End Device Serial API selects the list by its own keys, so its list for the time without keys is the one of
        /// <see cref="InclusionStates.IncludedNonSecurely"/> whatever <see cref="NifInclusionState"/> is.
        /// </summary>
        public byte[] GetNifCommandClasses(InclusionStates state)
        {
            bool nonSecureOnly = state == InclusionStates.IncludedSecurely || _isAccessEndDevice;
            return nonSecureOnly ? GetNonSecureCommandClasses() : GetCommandClasses(NodeTag);
        }

        /// <summary>
        /// The configured Command Classes of the own node that it does not support securely.
        /// </summary>
        public byte[] GetNonSecureCommandClasses()
        {
            return GetSecureFilteredCommandClasses(GetCommandClasses(NodeTag), false);
        }

        public virtual byte[] GetCommandClasses()
        {
            return GetCommandClasses(NodeTag);
        }

        public virtual byte[] GetCommandClasses(NodeTag node)
        {
            return Nodes[node].GetCommandClasses();
        }

        private byte[] _commandClassesSecureVirtual;
        public void SetCommandClassesSecureVirtual(byte[] cmdClasses)
        {
            _commandClassesSecureVirtual = cmdClasses;
        }

        public byte[] GetVirtualSecureCommandClasses()
        {
            return _commandClassesSecureVirtual;
        }

        public bool IsSecuritySchemeEnabled(SecuritySchemes scheme)
        {
            bool ret = false;
            switch (scheme)
            {
                case SecuritySchemes.NONE:
                    ret = true;
                    break;
                case SecuritySchemes.S2_UNAUTHENTICATED:
                    ret = IsEnabledS2_UNAUTHENTICATED;
                    break;
                case SecuritySchemes.S2_AUTHENTICATED:
                    ret = IsEnabledS2_AUTHENTICATED;
                    break;
                case SecuritySchemes.S2_ACCESS:
                    ret = IsEnabledS2_ACCESS;
                    break;
                case SecuritySchemes.S0:
                    ret = IsEnabledS0;
                    break;
                case SecuritySchemes.S2_TEMP:
                    ret = true;
                    break;
                default:
                    break;
            }
            return ret;
        }

        private void AddSecurityScheme(SecuritySchemes addScheme)
        {
            var schemes = GetSecuritySchemes();
            if (schemes != null)
            {
                SetSecuritySchemes(schemes.Union(new[] { addScheme }).ToArray());
            }
            else
            {
                SetSecuritySchemes(new[] { addScheme });
            }
        }

        public bool IsCsaEnabled { get; set; }

        public byte[] HasCommandClass(object iD)
        {
            throw new NotImplementedException();
        }

        private bool _isEnabledS0;
        public bool IsEnabledS0
        {
            get { return _isEnabledS0; }
            set
            {
                if (value && !Nodes[NodeTag].HasSecurityScheme(SecuritySchemes.S0))
                {
                    AddSecurityScheme(SecuritySchemes.S0);
                }
                if (_isEnabledS0 != value && EnableSecuritySchemeSettingsChanged != null)
                {
                    EnableSecuritySchemeSettingsChanged(SecuritySchemes.S0, value);
                }
                _isEnabledS0 = value;
            }
        }

        public event Action<SecuritySchemes, bool> EnableSecuritySchemeSettingsChanged;

        private bool _isEnabledS2_UNAUTHENTICATED;
        public bool IsEnabledS2_UNAUTHENTICATED
        {
            get { return _isEnabledS2_UNAUTHENTICATED; }
            set
            {
                if (value && !Nodes[NodeTag].HasSecurityScheme(SecuritySchemes.S2_UNAUTHENTICATED))
                {
                    AddSecurityScheme(SecuritySchemes.S2_UNAUTHENTICATED);
                }
                if (_isEnabledS2_UNAUTHENTICATED != value && EnableSecuritySchemeSettingsChanged != null)
                {
                    EnableSecuritySchemeSettingsChanged(SecuritySchemes.S2_UNAUTHENTICATED, value);
                }
                _isEnabledS2_UNAUTHENTICATED = value;
            }
        }

        private bool _isEnabledS2_AUTHENTICATED;
        public bool IsEnabledS2_AUTHENTICATED
        {
            get { return _isEnabledS2_AUTHENTICATED; }
            set
            {
                if (value && !Nodes[NodeTag].HasSecurityScheme(SecuritySchemes.S2_AUTHENTICATED))
                {
                    AddSecurityScheme(SecuritySchemes.S2_AUTHENTICATED);
                }
                if (_isEnabledS2_AUTHENTICATED != value && EnableSecuritySchemeSettingsChanged != null)
                {
                    EnableSecuritySchemeSettingsChanged(SecuritySchemes.S2_AUTHENTICATED, value);
                }
                _isEnabledS2_AUTHENTICATED = value;
            }
        }

        private bool _isEnabledS2_ACCESS;
        public bool IsEnabledS2_ACCESS
        {
            get { return _isEnabledS2_ACCESS; }
            set
            {
                if (value && !Nodes[NodeTag].HasSecurityScheme(SecuritySchemes.S2_ACCESS))
                {
                    AddSecurityScheme(SecuritySchemes.S2_ACCESS);
                }
                if (_isEnabledS2_ACCESS != value && EnableSecuritySchemeSettingsChanged != null)
                {
                    EnableSecuritySchemeSettingsChanged(SecuritySchemes.S2_ACCESS, value);
                }
                _isEnabledS2_ACCESS = value;
            }
        }

        /// <summary>
        /// Stores the securely supported Command Classes a node reported. For the own node use
        /// <see cref="SetSecureCommandClasses(byte[])"/>.
        /// </summary>
        public void SetSecureCommandClasses(NodeTag node, byte[] cmdClasses)
        {
            Nodes[node].SetSecureCommandClasses(cmdClasses);
        }

        /// <summary>
        /// Sets the Command Classes the own node supports securely; null makes every Command Class securely supported.
        /// The <see cref="AlwaysNifCommandClasses"/>, the Security 0 Command Class and the Command Class mark in the list are
        /// ignored. An extended Command Class takes two bytes.
        /// </summary>
        public void SetSecureCommandClasses(byte[] cmdClasses)
        {
            _ownSecureCommandClasses = cmdClasses == null ? null : SplitCommandClasses(cmdClasses);
        }

        public int GetTimeoutValue(NodeTag[] nodeIds, bool IsInclusion)
        {
            //Timeout Constants ms
            const int BASIC = 65000;
            const int LISTENING = 217;
            const int FLIRS = 3517;
            const int NETWRORK = 732;

            int ret = BASIC;
            if (nodeIds != null && nodeIds.Length > 0)
            {
                int listenningNodesCount = 0;
                int flirsNodesCount = 0;
                int networkNodesCount = 0;
                foreach (var nodeId in nodeIds)
                {
                    if (!nodeId.Equals(NodeTag.Id))
                    {
                        if (Nodes[nodeId].IsListening)
                        {
                            listenningNodesCount++;
                        }
                        if (Nodes[nodeId].IsFlirs)
                        {
                            flirsNodesCount++;
                        }
                        networkNodesCount++;
                    }
                }
                ret = BASIC +
                    listenningNodesCount * LISTENING +
                    flirsNodesCount * FLIRS +
                    networkNodesCount * NETWRORK;
            }
            return ret;
        }

        public bool IsBridgeController
        {
            get { return Library == Libraries.ControllerBridgeLib; }
        }

        public Libraries Library { get; set; }
        public byte SerialApiVersion { get; set; }
        public byte SerialApplicationVersion { get; set; }
        public byte SerialApplicationRevision { get; set; }
        public byte HardwareVersion { get; set; }
        public bool IsZipGateway { get; private set; }
        public BitArray SupportedSerialApiCommands { get; set; }
        public BitArray ExtendedSetupSupportedSubCommands { get; set; }
        #region SendDataSettings

        public int DelayWakeUpNoMoreInformationMs { get; set; } = 100;
        public int S0MaxBytesPerFrameSize { get; set; } = 26;
        public int TransportServiceMaxSegmentSize { get; set; } = 46;
        public int TransportServiceMaxLRSegmentSize { get; set; } = 148;
        public int RequestTimeoutMs { get; set; } = 1150;
        public int DelayResponseMs { get; set; }
        public int? InclusionControllerInitiateRequestTimeoutMs { get; set; }
        public SupervisionReportStatuses SupervisionReportStatusResponse { get; set; } = SupervisionReportStatuses.SUCCESS;

        public int SupervisionDuration { get; set; } = 0;

        public int SupervisionMoreStatusUpdates { get; set; } = 0;

        #endregion

        public void SetApplicationNodeInformation(DeviceOptions deviceOptions, byte generic, byte specific, byte[] cmdClasses)
        {
            var nif = GetNodeInfo();
            nif = NodeInfo.UpdateTo(nif, deviceOptions, generic, specific);
            SetNodeInfo(nif);
            SetCommandClasses(cmdClasses);
        }

        public bool IsSupportedSerialApiCommand(byte cmd)
        {
            return SupportedSerialApiCommands == null || SupportedSerialApiCommands[cmd];
        }
    }

    public enum NodeIdBaseTypes
    {
        Base1,
        Base2
    }

    public static class DefaultTimeouts
    {
        public static int EXPIRED_EXTRA_TIMEOUT = 500;
        public static int REQUEST_NODE_INFO_TIMEOUT = 5000;
        public static int TRANSPORT_SERVICE_SEGMENT_COMPLETE_TIMEOUT = 1000;
        public static int SECURITY_S2_KEX_GET_TIMEOUT = 30000;
        public static int SECURITY_S2_KEX_SET_TIMEOUT = 240000;
        public static int SECURITY_S2_NONCE_REQUEST_INCLUSION_TIMEOUT = 10000;
        public static int SECURITY_S2_NONCE_REQUEST_TIMEOUT = 20000;
        public static int SECURITY_S0_NONCE_REQUEST_INCLUSION_TIMEOUT = 10000;
        public static int SECURITY_S0_NONCE_REQUEST_TIMEOUT = 20000;
    }
}
