using LightProto;
using MemoryPack;
using System;
using System.Collections.Generic;
using MongoDB.Bson.Serialization.Attributes;
using Fantasy;
using Fantasy.Pool;
using Fantasy.Network.Interface;
using Fantasy.Serialize;

// ReSharper disable InconsistentNaming
// ReSharper disable CollectionNeverUpdated.Global
// ReSharper disable RedundantTypeArgumentsOfMethod
// ReSharper disable PartialTypeWithSinglePart
// ReSharper disable UnusedAutoPropertyAccessor.Global
// ReSharper disable PreferConcreteValueOverDefault
// ReSharper disable RedundantNameQualifier
// ReSharper disable MemberCanBePrivate.Global
// ReSharper disable CheckNamespace
// ReSharper disable FieldCanBeMadeReadOnly.Global
// ReSharper disable RedundantUsingDirective
// ReSharper disable ConditionIsAlwaysTrueOrFalseAccordingToNullableAPIContract
#pragma warning disable CS8625 // Cannot convert null literal to non-nullable reference type.
#pragma warning disable CS8618
#pragma warning disable CS8601 // Possible null reference assignment in generated message copies.
namespace Fantasy
{
    [Serializable]
    [ProtoContract]
    public partial class CreateMatchSeat : AMessage, IDisposable
    {
        public static CreateMatchSeat Create(bool autoReturn = true)
        {
            var createMatchSeat = MessageObjectPool<CreateMatchSeat>.Rent();
            createMatchSeat.AutoReturn = autoReturn;
            
            if (!autoReturn)
            {
                createMatchSeat.SetIsPool(false);
            }
            
            return createMatchSeat;
        }
        
        public void Return()
        {
            if (!AutoReturn)
            {
                SetIsPool(true);
                AutoReturn = true;
            }
            else if (!IsPool())
            {
                return;
            }
            Dispose();
        }

        public void Dispose()
        {
            if (!IsPool()) return; 
            PlayerId = default;
            Seat = default;
            Team = default;
            InitialSessionVersion = default;
            MessageObjectPool<CreateMatchSeat>.Return(this);
        }

        public void CopyTo(ref CreateMatchSeat other)
        {
            if (other == null)
            {
                other = Create(false);
            }
            other.PlayerId = PlayerId;
            other.Seat = Seat;
            other.Team = Team;
            other.InitialSessionVersion = InitialSessionVersion;

        }

        public CreateMatchSeat DeepCopy()
        {
            var other = Create(false);
            CopyTo(ref other);
            return other;
        }
        [ProtoMember(1)]
        public long PlayerId { get; set; }
        [ProtoMember(2)]
        public uint Seat { get; set; }
        [ProtoMember(3)]
        public uint Team { get; set; }
        [ProtoMember(4)]
        public ulong InitialSessionVersion { get; set; }
    }
    [Serializable]
    [ProtoContract]
    public partial class CreatedInputBinding : AMessage, IDisposable
    {
        public static CreatedInputBinding Create(bool autoReturn = true)
        {
            var createdInputBinding = MessageObjectPool<CreatedInputBinding>.Rent();
            createdInputBinding.AutoReturn = autoReturn;
            
            if (!autoReturn)
            {
                createdInputBinding.SetIsPool(false);
            }
            
            return createdInputBinding;
        }
        
        public void Return()
        {
            if (!AutoReturn)
            {
                SetIsPool(true);
                AutoReturn = true;
            }
            else if (!IsPool())
            {
                return;
            }
            Dispose();
        }

        public void Dispose()
        {
            if (!IsPool()) return; 
            PlayerId = default;
            Seat = default;
            SessionVersion = default;
            InputAddress = default;
            MessageObjectPool<CreatedInputBinding>.Return(this);
        }

        public void CopyTo(ref CreatedInputBinding other)
        {
            if (other == null)
            {
                other = Create(false);
            }
            other.PlayerId = PlayerId;
            other.Seat = Seat;
            other.SessionVersion = SessionVersion;
            other.InputAddress = InputAddress;

        }

        public CreatedInputBinding DeepCopy()
        {
            var other = Create(false);
            CopyTo(ref other);
            return other;
        }
        [ProtoMember(1)]
        public long PlayerId { get; set; }
        [ProtoMember(2)]
        public uint Seat { get; set; }
        [ProtoMember(3)]
        public ulong SessionVersion { get; set; }
        [ProtoMember(4)]
        public long InputAddress { get; set; }
    }
    [Serializable]
    [ProtoContract]
    public partial class StartReceiver : AMessage, IDisposable
    {
        public static StartReceiver Create(bool autoReturn = true)
        {
            var startReceiver = MessageObjectPool<StartReceiver>.Rent();
            startReceiver.AutoReturn = autoReturn;
            
            if (!autoReturn)
            {
                startReceiver.SetIsPool(false);
            }
            
            return startReceiver;
        }
        
        public void Return()
        {
            if (!AutoReturn)
            {
                SetIsPool(true);
                AutoReturn = true;
            }
            else if (!IsPool())
            {
                return;
            }
            Dispose();
        }

        public void Dispose()
        {
            if (!IsPool()) return; 
            PlayerId = default;
            SessionVersion = default;
            GateSessionAddress = default;
            MessageObjectPool<StartReceiver>.Return(this);
        }

        public void CopyTo(ref StartReceiver other)
        {
            if (other == null)
            {
                other = Create(false);
            }
            other.PlayerId = PlayerId;
            other.SessionVersion = SessionVersion;
            other.GateSessionAddress = GateSessionAddress;

        }

        public StartReceiver DeepCopy()
        {
            var other = Create(false);
            CopyTo(ref other);
            return other;
        }
        [ProtoMember(1)]
        public long PlayerId { get; set; }
        [ProtoMember(2)]
        public ulong SessionVersion { get; set; }
        [ProtoMember(3)]
        public long GateSessionAddress { get; set; }
    }
    [Serializable]
    [ProtoContract]
    public partial class ResultSeat : AMessage, IDisposable
    {
        public static ResultSeat Create(bool autoReturn = true)
        {
            var resultSeat = MessageObjectPool<ResultSeat>.Rent();
            resultSeat.AutoReturn = autoReturn;
            
            if (!autoReturn)
            {
                resultSeat.SetIsPool(false);
            }
            
            return resultSeat;
        }
        
        public void Return()
        {
            if (!AutoReturn)
            {
                SetIsPool(true);
                AutoReturn = true;
            }
            else if (!IsPool())
            {
                return;
            }
            Dispose();
        }

        public void Dispose()
        {
            if (!IsPool()) return; 
            PlayerId = default;
            Seat = default;
            Team = default;
            MessageObjectPool<ResultSeat>.Return(this);
        }

        public void CopyTo(ref ResultSeat other)
        {
            if (other == null)
            {
                other = Create(false);
            }
            other.PlayerId = PlayerId;
            other.Seat = Seat;
            other.Team = Team;

        }

        public ResultSeat DeepCopy()
        {
            var other = Create(false);
            CopyTo(ref other);
            return other;
        }
        [ProtoMember(1)]
        public long PlayerId { get; set; }
        [ProtoMember(2)]
        public uint Seat { get; set; }
        [ProtoMember(3)]
        public uint Team { get; set; }
    }
    [Serializable]
    [ProtoContract]
    public partial class G2B_CreateMatchRequest : AMessage, IAddressRequest
    {
        public static G2B_CreateMatchRequest Create(bool autoReturn = true)
        {
            var g2B_CreateMatchRequest = MessageObjectPool<G2B_CreateMatchRequest>.Rent();
            g2B_CreateMatchRequest.AutoReturn = autoReturn;
            
            if (!autoReturn)
            {
                g2B_CreateMatchRequest.SetIsPool(false);
            }
            
            return g2B_CreateMatchRequest;
        }
        
        public void Return()
        {
            if (!AutoReturn)
            {
                SetIsPool(true);
                AutoReturn = true;
            }
            else if (!IsPool())
            {
                return;
            }
            Dispose();
        }

        public void Dispose()
        {
            if (!IsPool()) return; 
            MatchId = default;
            RoomId = default;
            GateAddress = default;
            SimulationVersion = default;
            MapId = default;
            MapVersion = default;
            RulesVersion = default;
            RandomSeed = default;
            foreach (var __t in Roster) __t.Dispose();
            Roster.Clear();
            MessageObjectPool<G2B_CreateMatchRequest>.Return(this);
        }

        public void CopyTo(ref G2B_CreateMatchRequest other)
        {
            if (other == null)
            {
                other = Create(false);
            }
            other.MatchId = MatchId;
            other.RoomId = RoomId;
            other.GateAddress = GateAddress;
            other.SimulationVersion = SimulationVersion;
            other.MapId = MapId;
            other.MapVersion = MapVersion;
            other.RulesVersion = RulesVersion;
            other.RandomSeed = RandomSeed;
            other.Roster = new List<CreateMatchSeat>(Roster.Count);
            foreach (var __item in Roster) other.Roster.Add(__item.DeepCopy());

        }

        public G2B_CreateMatchRequest DeepCopy()
        {
            var other = Create(false);
            CopyTo(ref other);
            return other;
        }
        public uint OpCode() { return InnerOpcode.G2B_CreateMatchRequest; } 
        [ProtoIgnore]
        public B2G_CreateMatchResponse ResponseType { get; set; }
        [ProtoMember(1)]
        public long MatchId { get; set; }
        [ProtoMember(2)]
        public long RoomId { get; set; }
        [ProtoMember(3)]
        public long GateAddress { get; set; }
        [ProtoMember(4)]
        public uint SimulationVersion { get; set; }
        [ProtoMember(5)]
        public uint MapId { get; set; }
        [ProtoMember(6)]
        public uint MapVersion { get; set; }
        [ProtoMember(7)]
        public uint RulesVersion { get; set; }
        [ProtoMember(8)]
        public uint RandomSeed { get; set; }
        [ProtoMember(9)]
        public List<CreateMatchSeat> Roster { get; set; } = new List<CreateMatchSeat>();
    }
    [Serializable]
    [ProtoContract]
    public partial class B2G_CreateMatchResponse : AMessage, IAddressResponse
    {
        public static B2G_CreateMatchResponse Create(bool autoReturn = true)
        {
            var b2G_CreateMatchResponse = MessageObjectPool<B2G_CreateMatchResponse>.Rent();
            b2G_CreateMatchResponse.AutoReturn = autoReturn;
            
            if (!autoReturn)
            {
                b2G_CreateMatchResponse.SetIsPool(false);
            }
            
            return b2G_CreateMatchResponse;
        }
        
        public void Return()
        {
            if (!AutoReturn)
            {
                SetIsPool(true);
                AutoReturn = true;
            }
            else if (!IsPool())
            {
                return;
            }
            Dispose();
        }

        public void Dispose()
        {
            if (!IsPool()) return; 
            ErrorCode = 0;
            MatchId = default;
            Status = default;
            BattleAddress = default;
            foreach (var __t in Bindings) __t.Dispose();
            Bindings.Clear();
            MessageObjectPool<B2G_CreateMatchResponse>.Return(this);
        }

        public void CopyTo(ref B2G_CreateMatchResponse other)
        {
            if (other == null)
            {
                other = Create(false);
            }
            other.ErrorCode = ErrorCode;
            other.MatchId = MatchId;
            other.Status = Status;
            other.BattleAddress = BattleAddress;
            other.Bindings = new List<CreatedInputBinding>(Bindings.Count);
            foreach (var __item in Bindings) other.Bindings.Add(__item.DeepCopy());

        }

        public B2G_CreateMatchResponse DeepCopy()
        {
            var other = Create(false);
            CopyTo(ref other);
            return other;
        }
        public uint OpCode() { return InnerOpcode.B2G_CreateMatchResponse; } 
        [ProtoMember(5)]
        public uint ErrorCode { get; set; }
        [ProtoMember(1)]
        public long MatchId { get; set; }
        [ProtoMember(2)]
        public uint Status { get; set; }
        [ProtoMember(3)]
        public long BattleAddress { get; set; }
        [ProtoMember(4)]
        public List<CreatedInputBinding> Bindings { get; set; } = new List<CreatedInputBinding>();
    }
    [Serializable]
    [ProtoContract]
    public partial class G2B_QueryMatchStatusRequest : AMessage, IAddressRequest
    {
        public static G2B_QueryMatchStatusRequest Create(bool autoReturn = true)
        {
            var g2B_QueryMatchStatusRequest = MessageObjectPool<G2B_QueryMatchStatusRequest>.Rent();
            g2B_QueryMatchStatusRequest.AutoReturn = autoReturn;
            
            if (!autoReturn)
            {
                g2B_QueryMatchStatusRequest.SetIsPool(false);
            }
            
            return g2B_QueryMatchStatusRequest;
        }
        
        public void Return()
        {
            if (!AutoReturn)
            {
                SetIsPool(true);
                AutoReturn = true;
            }
            else if (!IsPool())
            {
                return;
            }
            Dispose();
        }

        public void Dispose()
        {
            if (!IsPool()) return; 
            MatchId = default;
            MessageObjectPool<G2B_QueryMatchStatusRequest>.Return(this);
        }

        public void CopyTo(ref G2B_QueryMatchStatusRequest other)
        {
            if (other == null)
            {
                other = Create(false);
            }
            other.MatchId = MatchId;

        }

        public G2B_QueryMatchStatusRequest DeepCopy()
        {
            var other = Create(false);
            CopyTo(ref other);
            return other;
        }
        public uint OpCode() { return InnerOpcode.G2B_QueryMatchStatusRequest; } 
        [ProtoIgnore]
        public B2G_QueryMatchStatusResponse ResponseType { get; set; }
        [ProtoMember(1)]
        public long MatchId { get; set; }
    }
    [Serializable]
    [ProtoContract]
    public partial class B2G_QueryMatchStatusResponse : AMessage, IAddressResponse
    {
        public static B2G_QueryMatchStatusResponse Create(bool autoReturn = true)
        {
            var b2G_QueryMatchStatusResponse = MessageObjectPool<B2G_QueryMatchStatusResponse>.Rent();
            b2G_QueryMatchStatusResponse.AutoReturn = autoReturn;
            
            if (!autoReturn)
            {
                b2G_QueryMatchStatusResponse.SetIsPool(false);
            }
            
            return b2G_QueryMatchStatusResponse;
        }
        
        public void Return()
        {
            if (!AutoReturn)
            {
                SetIsPool(true);
                AutoReturn = true;
            }
            else if (!IsPool())
            {
                return;
            }
            Dispose();
        }

        public void Dispose()
        {
            if (!IsPool()) return; 
            ErrorCode = 0;
            MatchId = default;
            Status = default;
            BattleAddress = default;
            MessageObjectPool<B2G_QueryMatchStatusResponse>.Return(this);
        }

        public void CopyTo(ref B2G_QueryMatchStatusResponse other)
        {
            if (other == null)
            {
                other = Create(false);
            }
            other.ErrorCode = ErrorCode;
            other.MatchId = MatchId;
            other.Status = Status;
            other.BattleAddress = BattleAddress;

        }

        public B2G_QueryMatchStatusResponse DeepCopy()
        {
            var other = Create(false);
            CopyTo(ref other);
            return other;
        }
        public uint OpCode() { return InnerOpcode.B2G_QueryMatchStatusResponse; } 
        [ProtoMember(4)]
        public uint ErrorCode { get; set; }
        [ProtoMember(1)]
        public long MatchId { get; set; }
        [ProtoMember(2)]
        public uint Status { get; set; }
        [ProtoMember(3)]
        public long BattleAddress { get; set; }
    }
    [Serializable]
    [ProtoContract]
    public partial class G2B_AbortMatchStartRequest : AMessage, IAddressRequest
    {
        public static G2B_AbortMatchStartRequest Create(bool autoReturn = true)
        {
            var g2B_AbortMatchStartRequest = MessageObjectPool<G2B_AbortMatchStartRequest>.Rent();
            g2B_AbortMatchStartRequest.AutoReturn = autoReturn;
            
            if (!autoReturn)
            {
                g2B_AbortMatchStartRequest.SetIsPool(false);
            }
            
            return g2B_AbortMatchStartRequest;
        }
        
        public void Return()
        {
            if (!AutoReturn)
            {
                SetIsPool(true);
                AutoReturn = true;
            }
            else if (!IsPool())
            {
                return;
            }
            Dispose();
        }

        public void Dispose()
        {
            if (!IsPool()) return; 
            MatchId = default;
            MessageObjectPool<G2B_AbortMatchStartRequest>.Return(this);
        }

        public void CopyTo(ref G2B_AbortMatchStartRequest other)
        {
            if (other == null)
            {
                other = Create(false);
            }
            other.MatchId = MatchId;

        }

        public G2B_AbortMatchStartRequest DeepCopy()
        {
            var other = Create(false);
            CopyTo(ref other);
            return other;
        }
        public uint OpCode() { return InnerOpcode.G2B_AbortMatchStartRequest; } 
        [ProtoIgnore]
        public B2G_AbortMatchStartResponse ResponseType { get; set; }
        [ProtoMember(1)]
        public long MatchId { get; set; }
    }
    [Serializable]
    [ProtoContract]
    public partial class B2G_AbortMatchStartResponse : AMessage, IAddressResponse
    {
        public static B2G_AbortMatchStartResponse Create(bool autoReturn = true)
        {
            var b2G_AbortMatchStartResponse = MessageObjectPool<B2G_AbortMatchStartResponse>.Rent();
            b2G_AbortMatchStartResponse.AutoReturn = autoReturn;
            
            if (!autoReturn)
            {
                b2G_AbortMatchStartResponse.SetIsPool(false);
            }
            
            return b2G_AbortMatchStartResponse;
        }
        
        public void Return()
        {
            if (!AutoReturn)
            {
                SetIsPool(true);
                AutoReturn = true;
            }
            else if (!IsPool())
            {
                return;
            }
            Dispose();
        }

        public void Dispose()
        {
            if (!IsPool()) return; 
            ErrorCode = 0;
            MatchId = default;
            Status = default;
            BattleAddress = default;
            MessageObjectPool<B2G_AbortMatchStartResponse>.Return(this);
        }

        public void CopyTo(ref B2G_AbortMatchStartResponse other)
        {
            if (other == null)
            {
                other = Create(false);
            }
            other.ErrorCode = ErrorCode;
            other.MatchId = MatchId;
            other.Status = Status;
            other.BattleAddress = BattleAddress;

        }

        public B2G_AbortMatchStartResponse DeepCopy()
        {
            var other = Create(false);
            CopyTo(ref other);
            return other;
        }
        public uint OpCode() { return InnerOpcode.B2G_AbortMatchStartResponse; } 
        [ProtoMember(4)]
        public uint ErrorCode { get; set; }
        [ProtoMember(1)]
        public long MatchId { get; set; }
        [ProtoMember(2)]
        public uint Status { get; set; }
        [ProtoMember(3)]
        public long BattleAddress { get; set; }
    }
    [Serializable]
    [ProtoContract]
    public partial class G2B_ActivateMatchRequest : AMessage, IAddressRequest
    {
        public static G2B_ActivateMatchRequest Create(bool autoReturn = true)
        {
            var g2B_ActivateMatchRequest = MessageObjectPool<G2B_ActivateMatchRequest>.Rent();
            g2B_ActivateMatchRequest.AutoReturn = autoReturn;
            
            if (!autoReturn)
            {
                g2B_ActivateMatchRequest.SetIsPool(false);
            }
            
            return g2B_ActivateMatchRequest;
        }
        
        public void Return()
        {
            if (!AutoReturn)
            {
                SetIsPool(true);
                AutoReturn = true;
            }
            else if (!IsPool())
            {
                return;
            }
            Dispose();
        }

        public void Dispose()
        {
            if (!IsPool()) return; 
            MatchId = default;
            foreach (var __t in Receivers) __t.Dispose();
            Receivers.Clear();
            MessageObjectPool<G2B_ActivateMatchRequest>.Return(this);
        }

        public void CopyTo(ref G2B_ActivateMatchRequest other)
        {
            if (other == null)
            {
                other = Create(false);
            }
            other.MatchId = MatchId;
            other.Receivers = new List<StartReceiver>(Receivers.Count);
            foreach (var __item in Receivers) other.Receivers.Add(__item.DeepCopy());

        }

        public G2B_ActivateMatchRequest DeepCopy()
        {
            var other = Create(false);
            CopyTo(ref other);
            return other;
        }
        public uint OpCode() { return InnerOpcode.G2B_ActivateMatchRequest; } 
        [ProtoIgnore]
        public B2G_ActivateMatchResponse ResponseType { get; set; }
        [ProtoMember(1)]
        public long MatchId { get; set; }
        [ProtoMember(2)]
        public List<StartReceiver> Receivers { get; set; } = new List<StartReceiver>();
    }
    [Serializable]
    [ProtoContract]
    public partial class B2G_ActivateMatchResponse : AMessage, IAddressResponse
    {
        public static B2G_ActivateMatchResponse Create(bool autoReturn = true)
        {
            var b2G_ActivateMatchResponse = MessageObjectPool<B2G_ActivateMatchResponse>.Rent();
            b2G_ActivateMatchResponse.AutoReturn = autoReturn;
            
            if (!autoReturn)
            {
                b2G_ActivateMatchResponse.SetIsPool(false);
            }
            
            return b2G_ActivateMatchResponse;
        }
        
        public void Return()
        {
            if (!AutoReturn)
            {
                SetIsPool(true);
                AutoReturn = true;
            }
            else if (!IsPool())
            {
                return;
            }
            Dispose();
        }

        public void Dispose()
        {
            if (!IsPool()) return; 
            ErrorCode = 0;
            MatchId = default;
            Status = default;
            MessageObjectPool<B2G_ActivateMatchResponse>.Return(this);
        }

        public void CopyTo(ref B2G_ActivateMatchResponse other)
        {
            if (other == null)
            {
                other = Create(false);
            }
            other.ErrorCode = ErrorCode;
            other.MatchId = MatchId;
            other.Status = Status;

        }

        public B2G_ActivateMatchResponse DeepCopy()
        {
            var other = Create(false);
            CopyTo(ref other);
            return other;
        }
        public uint OpCode() { return InnerOpcode.B2G_ActivateMatchResponse; } 
        [ProtoMember(3)]
        public uint ErrorCode { get; set; }
        [ProtoMember(1)]
        public long MatchId { get; set; }
        [ProtoMember(2)]
        public uint Status { get; set; }
    }
    [Serializable]
    [ProtoContract]
    public partial class G2B_ResumeBattleRequest : AMessage, IAddressRequest
    {
        public static G2B_ResumeBattleRequest Create(bool autoReturn = true)
        {
            var g2B_ResumeBattleRequest = MessageObjectPool<G2B_ResumeBattleRequest>.Rent();
            g2B_ResumeBattleRequest.AutoReturn = autoReturn;
            
            if (!autoReturn)
            {
                g2B_ResumeBattleRequest.SetIsPool(false);
            }
            
            return g2B_ResumeBattleRequest;
        }
        
        public void Return()
        {
            if (!AutoReturn)
            {
                SetIsPool(true);
                AutoReturn = true;
            }
            else if (!IsPool())
            {
                return;
            }
            Dispose();
        }

        public void Dispose()
        {
            if (!IsPool()) return; 
            MatchId = default;
            PlayerId = default;
            SessionVersion = default;
            GateSessionAddress = default;
            RequestId = default;
            MessageObjectPool<G2B_ResumeBattleRequest>.Return(this);
        }

        public void CopyTo(ref G2B_ResumeBattleRequest other)
        {
            if (other == null)
            {
                other = Create(false);
            }
            other.MatchId = MatchId;
            other.PlayerId = PlayerId;
            other.SessionVersion = SessionVersion;
            other.GateSessionAddress = GateSessionAddress;
            other.RequestId = RequestId;

        }

        public G2B_ResumeBattleRequest DeepCopy()
        {
            var other = Create(false);
            CopyTo(ref other);
            return other;
        }
        public uint OpCode() { return InnerOpcode.G2B_ResumeBattleRequest; } 
        [ProtoIgnore]
        public B2G_ResumeBattleResponse ResponseType { get; set; }
        [ProtoMember(1)]
        public long MatchId { get; set; }
        [ProtoMember(2)]
        public long PlayerId { get; set; }
        [ProtoMember(3)]
        public ulong SessionVersion { get; set; }
        [ProtoMember(4)]
        public long GateSessionAddress { get; set; }
        [ProtoMember(5)]
        public ulong RequestId { get; set; }
    }
    [Serializable]
    [ProtoContract]
    public partial class B2G_ResumeBattleResponse : AMessage, IAddressResponse
    {
        public static B2G_ResumeBattleResponse Create(bool autoReturn = true)
        {
            var b2G_ResumeBattleResponse = MessageObjectPool<B2G_ResumeBattleResponse>.Rent();
            b2G_ResumeBattleResponse.AutoReturn = autoReturn;
            
            if (!autoReturn)
            {
                b2G_ResumeBattleResponse.SetIsPool(false);
            }
            
            return b2G_ResumeBattleResponse;
        }
        
        public void Return()
        {
            if (!AutoReturn)
            {
                SetIsPool(true);
                AutoReturn = true;
            }
            else if (!IsPool())
            {
                return;
            }
            Dispose();
        }

        public void Dispose()
        {
            if (!IsPool()) return; 
            ErrorCode = 0;
            MatchId = default;
            SessionVersion = default;
            RequestId = default;
            InputAddress = default;
            MessageObjectPool<B2G_ResumeBattleResponse>.Return(this);
        }

        public void CopyTo(ref B2G_ResumeBattleResponse other)
        {
            if (other == null)
            {
                other = Create(false);
            }
            other.ErrorCode = ErrorCode;
            other.MatchId = MatchId;
            other.SessionVersion = SessionVersion;
            other.RequestId = RequestId;
            other.InputAddress = InputAddress;

        }

        public B2G_ResumeBattleResponse DeepCopy()
        {
            var other = Create(false);
            CopyTo(ref other);
            return other;
        }
        public uint OpCode() { return InnerOpcode.B2G_ResumeBattleResponse; } 
        [ProtoMember(5)]
        public uint ErrorCode { get; set; }
        [ProtoMember(1)]
        public long MatchId { get; set; }
        [ProtoMember(2)]
        public ulong SessionVersion { get; set; }
        [ProtoMember(3)]
        public ulong RequestId { get; set; }
        [ProtoMember(4)]
        public long InputAddress { get; set; }
    }
    [Serializable]
    [ProtoContract]
    public partial class G2B_GetBattleSnapshotRequest : AMessage, IAddressRequest
    {
        public static G2B_GetBattleSnapshotRequest Create(bool autoReturn = true)
        {
            var g2B_GetBattleSnapshotRequest = MessageObjectPool<G2B_GetBattleSnapshotRequest>.Rent();
            g2B_GetBattleSnapshotRequest.AutoReturn = autoReturn;
            
            if (!autoReturn)
            {
                g2B_GetBattleSnapshotRequest.SetIsPool(false);
            }
            
            return g2B_GetBattleSnapshotRequest;
        }
        
        public void Return()
        {
            if (!AutoReturn)
            {
                SetIsPool(true);
                AutoReturn = true;
            }
            else if (!IsPool())
            {
                return;
            }
            Dispose();
        }

        public void Dispose()
        {
            if (!IsPool()) return; 
            MatchId = default;
            PlayerId = default;
            SessionVersion = default;
            GateSessionAddress = default;
            RequestId = default;
            LastVerifiedFrame = default;
            MessageObjectPool<G2B_GetBattleSnapshotRequest>.Return(this);
        }

        public void CopyTo(ref G2B_GetBattleSnapshotRequest other)
        {
            if (other == null)
            {
                other = Create(false);
            }
            other.MatchId = MatchId;
            other.PlayerId = PlayerId;
            other.SessionVersion = SessionVersion;
            other.GateSessionAddress = GateSessionAddress;
            other.RequestId = RequestId;
            other.LastVerifiedFrame = LastVerifiedFrame;

        }

        public G2B_GetBattleSnapshotRequest DeepCopy()
        {
            var other = Create(false);
            CopyTo(ref other);
            return other;
        }
        public uint OpCode() { return InnerOpcode.G2B_GetBattleSnapshotRequest; } 
        [ProtoIgnore]
        public B2G_GetBattleSnapshotResponse ResponseType { get; set; }
        [ProtoMember(1)]
        public long MatchId { get; set; }
        [ProtoMember(2)]
        public long PlayerId { get; set; }
        [ProtoMember(3)]
        public ulong SessionVersion { get; set; }
        [ProtoMember(4)]
        public long GateSessionAddress { get; set; }
        [ProtoMember(5)]
        public ulong RequestId { get; set; }
        [ProtoMember(6)]
        public int LastVerifiedFrame { get; set; }
    }
    [Serializable]
    [ProtoContract]
    public partial class B2G_GetBattleSnapshotResponse : AMessage, IAddressResponse
    {
        public static B2G_GetBattleSnapshotResponse Create(bool autoReturn = true)
        {
            var b2G_GetBattleSnapshotResponse = MessageObjectPool<B2G_GetBattleSnapshotResponse>.Rent();
            b2G_GetBattleSnapshotResponse.AutoReturn = autoReturn;
            
            if (!autoReturn)
            {
                b2G_GetBattleSnapshotResponse.SetIsPool(false);
            }
            
            return b2G_GetBattleSnapshotResponse;
        }
        
        public void Return()
        {
            if (!AutoReturn)
            {
                SetIsPool(true);
                AutoReturn = true;
            }
            else if (!IsPool())
            {
                return;
            }
            Dispose();
        }

        public void Dispose()
        {
            if (!IsPool()) return; 
            ErrorCode = 0;
            MatchId = default;
            RequestId = default;
            CompletedFrame = default;
            MessageObjectPool<B2G_GetBattleSnapshotResponse>.Return(this);
        }

        public void CopyTo(ref B2G_GetBattleSnapshotResponse other)
        {
            if (other == null)
            {
                other = Create(false);
            }
            other.ErrorCode = ErrorCode;
            other.MatchId = MatchId;
            other.RequestId = RequestId;
            other.CompletedFrame = CompletedFrame;

        }

        public B2G_GetBattleSnapshotResponse DeepCopy()
        {
            var other = Create(false);
            CopyTo(ref other);
            return other;
        }
        public uint OpCode() { return InnerOpcode.B2G_GetBattleSnapshotResponse; } 
        [ProtoMember(4)]
        public uint ErrorCode { get; set; }
        [ProtoMember(1)]
        public long MatchId { get; set; }
        [ProtoMember(2)]
        public ulong RequestId { get; set; }
        [ProtoMember(3)]
        public int CompletedFrame { get; set; }
    }
    [Serializable]
    [ProtoContract]
    public partial class G2B_RevokeBattleBindingRequest : AMessage, IAddressRequest
    {
        public static G2B_RevokeBattleBindingRequest Create(bool autoReturn = true)
        {
            var g2B_RevokeBattleBindingRequest = MessageObjectPool<G2B_RevokeBattleBindingRequest>.Rent();
            g2B_RevokeBattleBindingRequest.AutoReturn = autoReturn;
            
            if (!autoReturn)
            {
                g2B_RevokeBattleBindingRequest.SetIsPool(false);
            }
            
            return g2B_RevokeBattleBindingRequest;
        }
        
        public void Return()
        {
            if (!AutoReturn)
            {
                SetIsPool(true);
                AutoReturn = true;
            }
            else if (!IsPool())
            {
                return;
            }
            Dispose();
        }

        public void Dispose()
        {
            if (!IsPool()) return; 
            MatchId = default;
            PlayerId = default;
            SessionVersion = default;
            MessageObjectPool<G2B_RevokeBattleBindingRequest>.Return(this);
        }

        public void CopyTo(ref G2B_RevokeBattleBindingRequest other)
        {
            if (other == null)
            {
                other = Create(false);
            }
            other.MatchId = MatchId;
            other.PlayerId = PlayerId;
            other.SessionVersion = SessionVersion;

        }

        public G2B_RevokeBattleBindingRequest DeepCopy()
        {
            var other = Create(false);
            CopyTo(ref other);
            return other;
        }
        public uint OpCode() { return InnerOpcode.G2B_RevokeBattleBindingRequest; } 
        [ProtoIgnore]
        public B2G_RevokeBattleBindingResponse ResponseType { get; set; }
        [ProtoMember(1)]
        public long MatchId { get; set; }
        [ProtoMember(2)]
        public long PlayerId { get; set; }
        [ProtoMember(3)]
        public ulong SessionVersion { get; set; }
    }
    [Serializable]
    [ProtoContract]
    public partial class B2G_RevokeBattleBindingResponse : AMessage, IAddressResponse
    {
        public static B2G_RevokeBattleBindingResponse Create(bool autoReturn = true)
        {
            var b2G_RevokeBattleBindingResponse = MessageObjectPool<B2G_RevokeBattleBindingResponse>.Rent();
            b2G_RevokeBattleBindingResponse.AutoReturn = autoReturn;
            
            if (!autoReturn)
            {
                b2G_RevokeBattleBindingResponse.SetIsPool(false);
            }
            
            return b2G_RevokeBattleBindingResponse;
        }
        
        public void Return()
        {
            if (!AutoReturn)
            {
                SetIsPool(true);
                AutoReturn = true;
            }
            else if (!IsPool())
            {
                return;
            }
            Dispose();
        }

        public void Dispose()
        {
            if (!IsPool()) return; 
            ErrorCode = 0;
            MatchId = default;
            PlayerId = default;
            SessionVersion = default;
            MessageObjectPool<B2G_RevokeBattleBindingResponse>.Return(this);
        }

        public void CopyTo(ref B2G_RevokeBattleBindingResponse other)
        {
            if (other == null)
            {
                other = Create(false);
            }
            other.ErrorCode = ErrorCode;
            other.MatchId = MatchId;
            other.PlayerId = PlayerId;
            other.SessionVersion = SessionVersion;

        }

        public B2G_RevokeBattleBindingResponse DeepCopy()
        {
            var other = Create(false);
            CopyTo(ref other);
            return other;
        }
        public uint OpCode() { return InnerOpcode.B2G_RevokeBattleBindingResponse; } 
        [ProtoMember(4)]
        public uint ErrorCode { get; set; }
        [ProtoMember(1)]
        public long MatchId { get; set; }
        [ProtoMember(2)]
        public long PlayerId { get; set; }
        [ProtoMember(3)]
        public ulong SessionVersion { get; set; }
    }
    [Serializable]
    [ProtoContract]
    public partial class G2B_LeaveBattleRequest : AMessage, IAddressRequest
    {
        public static G2B_LeaveBattleRequest Create(bool autoReturn = true)
        {
            var g2B_LeaveBattleRequest = MessageObjectPool<G2B_LeaveBattleRequest>.Rent();
            g2B_LeaveBattleRequest.AutoReturn = autoReturn;
            
            if (!autoReturn)
            {
                g2B_LeaveBattleRequest.SetIsPool(false);
            }
            
            return g2B_LeaveBattleRequest;
        }
        
        public void Return()
        {
            if (!AutoReturn)
            {
                SetIsPool(true);
                AutoReturn = true;
            }
            else if (!IsPool())
            {
                return;
            }
            Dispose();
        }

        public void Dispose()
        {
            if (!IsPool()) return; 
            MatchId = default;
            PlayerId = default;
            MessageObjectPool<G2B_LeaveBattleRequest>.Return(this);
        }

        public void CopyTo(ref G2B_LeaveBattleRequest other)
        {
            if (other == null)
            {
                other = Create(false);
            }
            other.MatchId = MatchId;
            other.PlayerId = PlayerId;

        }

        public G2B_LeaveBattleRequest DeepCopy()
        {
            var other = Create(false);
            CopyTo(ref other);
            return other;
        }
        public uint OpCode() { return InnerOpcode.G2B_LeaveBattleRequest; } 
        [ProtoIgnore]
        public B2G_LeaveBattleResponse ResponseType { get; set; }
        [ProtoMember(1)]
        public long MatchId { get; set; }
        [ProtoMember(2)]
        public long PlayerId { get; set; }
    }
    [Serializable]
    [ProtoContract]
    public partial class B2G_LeaveBattleResponse : AMessage, IAddressResponse
    {
        public static B2G_LeaveBattleResponse Create(bool autoReturn = true)
        {
            var b2G_LeaveBattleResponse = MessageObjectPool<B2G_LeaveBattleResponse>.Rent();
            b2G_LeaveBattleResponse.AutoReturn = autoReturn;
            
            if (!autoReturn)
            {
                b2G_LeaveBattleResponse.SetIsPool(false);
            }
            
            return b2G_LeaveBattleResponse;
        }
        
        public void Return()
        {
            if (!AutoReturn)
            {
                SetIsPool(true);
                AutoReturn = true;
            }
            else if (!IsPool())
            {
                return;
            }
            Dispose();
        }

        public void Dispose()
        {
            if (!IsPool()) return; 
            ErrorCode = 0;
            MatchId = default;
            PlayerId = default;
            RetireFrame = default;
            MessageObjectPool<B2G_LeaveBattleResponse>.Return(this);
        }

        public void CopyTo(ref B2G_LeaveBattleResponse other)
        {
            if (other == null)
            {
                other = Create(false);
            }
            other.ErrorCode = ErrorCode;
            other.MatchId = MatchId;
            other.PlayerId = PlayerId;
            other.RetireFrame = RetireFrame;

        }

        public B2G_LeaveBattleResponse DeepCopy()
        {
            var other = Create(false);
            CopyTo(ref other);
            return other;
        }
        public uint OpCode() { return InnerOpcode.B2G_LeaveBattleResponse; } 
        [ProtoMember(4)]
        public uint ErrorCode { get; set; }
        [ProtoMember(1)]
        public long MatchId { get; set; }
        [ProtoMember(2)]
        public long PlayerId { get; set; }
        [ProtoMember(3)]
        public int RetireFrame { get; set; }
    }
    [Serializable]
    [ProtoContract]
    public partial class B2G_SubmitMatchResultRequest : AMessage, IAddressRequest
    {
        public static B2G_SubmitMatchResultRequest Create(bool autoReturn = true)
        {
            var b2G_SubmitMatchResultRequest = MessageObjectPool<B2G_SubmitMatchResultRequest>.Rent();
            b2G_SubmitMatchResultRequest.AutoReturn = autoReturn;
            
            if (!autoReturn)
            {
                b2G_SubmitMatchResultRequest.SetIsPool(false);
            }
            
            return b2G_SubmitMatchResultRequest;
        }
        
        public void Return()
        {
            if (!AutoReturn)
            {
                SetIsPool(true);
                AutoReturn = true;
            }
            else if (!IsPool())
            {
                return;
            }
            Dispose();
        }

        public void Dispose()
        {
            if (!IsPool()) return; 
            MatchId = default;
            RoomId = default;
            SimulationVersion = default;
            MapId = default;
            MapVersion = default;
            RulesVersion = default;
            FinalFrame = default;
            UpperScore = default;
            LowerScore = default;
            Outcome = default;
            FinalHash = default;
            foreach (var __t in Roster) __t.Dispose();
            Roster.Clear();
            MessageObjectPool<B2G_SubmitMatchResultRequest>.Return(this);
        }

        public void CopyTo(ref B2G_SubmitMatchResultRequest other)
        {
            if (other == null)
            {
                other = Create(false);
            }
            other.MatchId = MatchId;
            other.RoomId = RoomId;
            other.SimulationVersion = SimulationVersion;
            other.MapId = MapId;
            other.MapVersion = MapVersion;
            other.RulesVersion = RulesVersion;
            other.FinalFrame = FinalFrame;
            other.UpperScore = UpperScore;
            other.LowerScore = LowerScore;
            other.Outcome = Outcome;
            other.FinalHash = FinalHash;
            other.Roster = new List<ResultSeat>(Roster.Count);
            foreach (var __item in Roster) other.Roster.Add(__item.DeepCopy());

        }

        public B2G_SubmitMatchResultRequest DeepCopy()
        {
            var other = Create(false);
            CopyTo(ref other);
            return other;
        }
        public uint OpCode() { return InnerOpcode.B2G_SubmitMatchResultRequest; } 
        [ProtoIgnore]
        public G2B_SubmitMatchResultResponse ResponseType { get; set; }
        [ProtoMember(1)]
        public long MatchId { get; set; }
        [ProtoMember(2)]
        public long RoomId { get; set; }
        [ProtoMember(3)]
        public uint SimulationVersion { get; set; }
        [ProtoMember(4)]
        public uint MapId { get; set; }
        [ProtoMember(5)]
        public uint MapVersion { get; set; }
        [ProtoMember(6)]
        public uint RulesVersion { get; set; }
        [ProtoMember(7)]
        public int FinalFrame { get; set; }
        [ProtoMember(8)]
        public uint UpperScore { get; set; }
        [ProtoMember(9)]
        public uint LowerScore { get; set; }
        [ProtoMember(10)]
        public uint Outcome { get; set; }
        [ProtoMember(11)]
        public ulong FinalHash { get; set; }
        [ProtoMember(12)]
        public List<ResultSeat> Roster { get; set; } = new List<ResultSeat>();
    }
    [Serializable]
    [ProtoContract]
    public partial class G2B_SubmitMatchResultResponse : AMessage, IAddressResponse
    {
        public static G2B_SubmitMatchResultResponse Create(bool autoReturn = true)
        {
            var g2B_SubmitMatchResultResponse = MessageObjectPool<G2B_SubmitMatchResultResponse>.Rent();
            g2B_SubmitMatchResultResponse.AutoReturn = autoReturn;
            
            if (!autoReturn)
            {
                g2B_SubmitMatchResultResponse.SetIsPool(false);
            }
            
            return g2B_SubmitMatchResultResponse;
        }
        
        public void Return()
        {
            if (!AutoReturn)
            {
                SetIsPool(true);
                AutoReturn = true;
            }
            else if (!IsPool())
            {
                return;
            }
            Dispose();
        }

        public void Dispose()
        {
            if (!IsPool()) return; 
            ErrorCode = 0;
            MatchId = default;
            Persisted = default;
            MessageObjectPool<G2B_SubmitMatchResultResponse>.Return(this);
        }

        public void CopyTo(ref G2B_SubmitMatchResultResponse other)
        {
            if (other == null)
            {
                other = Create(false);
            }
            other.ErrorCode = ErrorCode;
            other.MatchId = MatchId;
            other.Persisted = Persisted;

        }

        public G2B_SubmitMatchResultResponse DeepCopy()
        {
            var other = Create(false);
            CopyTo(ref other);
            return other;
        }
        public uint OpCode() { return InnerOpcode.G2B_SubmitMatchResultResponse; } 
        [ProtoMember(3)]
        public uint ErrorCode { get; set; }
        [ProtoMember(1)]
        public long MatchId { get; set; }
        [ProtoMember(2)]
        public bool Persisted { get; set; }
    }
}