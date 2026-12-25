using System;
using System.Collections.Generic;
using System.Numerics;
using NeuroBoneEditor.Core.Data;
using NeuroBoneEditor.Core.Extensions;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using FFXIVClientStructs.Havok.Animation.Rig;
using ImSharp;

namespace NeuroBoneEditor.Features;

/// <summary>The dot on the character in the game for the bone you point at.</summary>
public unsafe class BulletproofHighlightManager : IDisposable
{
    // ---- look and feel: change these to taste ----
    private const float ShowSeconds = 2.5f;      // how long it stays after you hover
    private const int MaxParents = 3;            // how many parent bones to trace
    private const float DotRadius = 4.5f;        // main dot
    private const float GlowRadius = 8f;         // soft glow around the main dot
    private const float ParentRadius = 2f;       // parent dots
    private const byte DotAlpha = 190;           // 255 = solid
    private const byte GlowAlpha = 70;
    private const byte ParentAlpha = 120;
    private const byte LineAlpha = 110;
    // pink (r, g, b)
    private const byte R = 255, G = 140, B = 200;

    private readonly IObjectTable _objectTable;
    private readonly IGameGui _gameGui;
    private readonly IDalamudPluginInterface _pi;

    private string? _activeBoneName;
    private DateTime _endTime;
    private readonly List<Vector2> _screens = new();
    private readonly Action<string>? _logError;
    private readonly Func<nint>? _characterAddress;
    private bool _errorLogged;

    public BulletproofHighlightManager(IObjectTable objectTable, IGameGui gameGui, IDalamudPluginInterface pi, Action<string>? logError = null, Func<nint>? characterAddress = null)
    {
        _objectTable = objectTable;
        _gameGui = gameGui;
        _pi = pi;
        _logError = logError;
        _characterAddress = characterAddress;
        _pi.UiBuilder.Draw += Draw;
    }

    public void NotifyHover(string? boneName)
    {
        if (string.IsNullOrEmpty(boneName)) return;
        _activeBoneName = boneName;
        _endTime = DateTime.UtcNow.AddSeconds(ShowSeconds);
    }

    /// <summary>Lets the highlight fade out within this many seconds, if it would stay longer.</summary>
    public void FadeWithin(float seconds)
    {
        var end = DateTime.UtcNow.AddSeconds(seconds);
        if (_endTime > end) _endTime = end;
    }

    /// <summary>Takes the highlight away at once.</summary>
    public void Clear()
        => _activeBoneName = null;

    /// <summary>Draws the dot, and makes sure a mistake in it can not stop the game.</summary>
    private void Draw()
    {
        try
        {
            DrawInner();
        }
        catch (Exception ex)
        {
            // a drawing problem should never crash the game
            if (!_errorLogged) { _errorLogged = true; _logError?.Invoke($"Bone highlight drawing failed, further errors are hidden: {ex}"); }
        }
    }

    /// <summary>Draws the dot on the bone that was pointed at, with the bones it hangs on, until it fades out.</summary>
    private void DrawInner()
    {
        if (string.IsNullOrEmpty(_activeBoneName)) return;
        var left = (float)(_endTime - DateTime.UtcNow).TotalSeconds;
        if (left <= 0f) { _activeBoneName = null; return; }

        nint address = _characterAddress?.Invoke() ?? 0;
        if (address == 0)
        {
            var player = _objectTable.LocalPlayer;
            if (player == null) return;
            address = player.Address;
        }

        var charPtr = (Character*)address;
        var drawObj = charPtr->GameObject.DrawObject;
        if (drawObj == null) return;
        var cBase = (CharacterBase*)drawObj;

        var skelly = cBase->Skeleton;
        if (skelly == null) return;

        // the skeleton's own world transform, including its scale
        var sp = skelly->Transform.Position;
        var sr = skelly->Transform.Rotation;
        var ss = skelly->Transform.Scale;
        var skelPos = new Vector3(sp.X, sp.Y, sp.Z);
        var skelRot = new Quaternion(sr.X, sr.Y, sr.Z, sr.W);
        var skelScale = new Vector3(ss.X, ss.Y, ss.Z);
        if (skelScale.X <= 0.01f || skelScale.Y <= 0.01f || skelScale.Z <= 0.01f) skelScale = Vector3.One;

        for (int i = 0; i < skelly->PartialSkeletonCount; i++)
        {
            var pose = skelly->PartialSkeletons[i].GetHavokPose(Constants.TruePoseIndex);
            if (pose == null) continue;

            for (int j = 0; j < pose->Skeleton->Bones.Length; j++)
            {
                if (pose->Skeleton->Bones[j].Name.String != _activeBoneName) continue;

                var screens = _screens;
                screens.Clear();
                int idx = j;
                for (int depth = 0; depth <= MaxParents && idx >= 0 && idx < pose->Skeleton->Bones.Length; depth++)
                {
                    var t = pose->AccessBoneModelSpace(idx, hkaPose.PropagateOrNot.DontPropagate);
                    if (t != null)
                    {
                        var mp = t->Translation.ToVector3();
                        if (float.IsNaN(mp.X) || float.IsNaN(mp.Y) || float.IsNaN(mp.Z)) break;
                        var world = skelPos + Vector3.Transform(mp * skelScale, skelRot);
                        if (!_gameGui.WorldToScreen(world, out var sc)) break;
                        screens.Add(sc);
                    }
                    idx = pose->Skeleton->ParentIndices[idx];
                }

                if (screens.Count == 0) return;

                var fade = Math.Clamp(left / 0.4f, 0f, 1f);
                var dl = Im.DrawList.Foreground;
                var lineCol = new Rgba32(R, G, B, (byte)(LineAlpha * fade));
                var parentCol = new Rgba32(R, G, B, (byte)(ParentAlpha * fade));
                var glowCol = new Rgba32(R, G, B, (byte)(GlowAlpha * fade));
                var dotCol = new Rgba32(R, G, B, (byte)(DotAlpha * fade));
                var coreCol = new Rgba32(255, 235, 245, (byte)(DotAlpha * fade));

                for (int k = 1; k < screens.Count; k++) dl.Shape.Line(screens[k - 1], screens[k], lineCol, 1.5f);
                for (int k = 1; k < screens.Count; k++) dl.Shape.CircleFilled(screens[k], ParentRadius, parentCol);

                dl.Shape.CircleFilled(screens[0], GlowRadius, glowCol);
                dl.Shape.CircleFilled(screens[0], DotRadius, dotCol);
                dl.Shape.CircleFilled(screens[0], DotRadius * 0.4f, coreCol);
                return;
            }
        }
    }

    public void Dispose() => _pi.UiBuilder.Draw -= Draw;
}
