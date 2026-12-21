#region Copyright & License Information
/*
 * Copyright (c) The OpenRA Developers and Contributors
 * This file is part of OpenRA, which is free software. It is made
 * available to you under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of
 * the License, or (at your option) any later version. For more
 * information, see COPYING.
 */
#endregion

using System;
using System.Linq;
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Mods.Common.Widgets.Logic;
using OpenRA.Network;
using OpenRA.Widgets;

namespace OpenRA.Mods.RAPX.Widgets.Logic
{
	/// <summary>
	/// Project X multiplayer window: Direct IP, Create and Back only. The engine's MultiplayerLogic always builds the
	/// server browser, which queries the OpenRA master server (other mods' public games and their player count); this
	/// one never contacts it, and games made with Create are never advertised there.
	/// </summary>
	public class PxMultiplayerLogic : ChromeLogic
	{
		static readonly Action DoNothing = () => { };

		readonly Action onStart;
		readonly Action onExit;

		[ObjectCreator.UseCtor]
		public PxMultiplayerLogic(Widget widget, ModData modData, Action onStart, Action onExit, ConnectionTarget directConnectEndPoint)
		{
			this.onStart = onStart;
			this.onExit = onExit;

			// Hosted games stay off the OpenRA master server list
			Game.Settings.Server.AdvertiseOnline = false;

			widget.Get<ButtonWidget>("DIRECTCONNECT_BUTTON").OnClick = () => OpenDirectConnect(null);

			var createServerButton = widget.Get<ButtonWidget>("CREATE_BUTTON");
			createServerButton.OnClick = () =>
			{
				var panel = Ui.OpenWindow("MULTIPLAYER_CREATESERVER_PANEL", new WidgetArgs
				{
					{ "openLobby", OpenLobby },
					{ "onExit", DoNothing }
				});

				var advertise = panel.GetOrNull("ADVERTISE_CHECKBOX");
				if (advertise != null)
					advertise.IsVisible = () => false;
			};

			createServerButton.Disabled = !modData.MapCache.Any(p => !p.Visibility.HasFlag(MapVisibility.Shellmap));

			widget.Get<ButtonWidget>("BACK_BUTTON").OnClick = () => { Ui.CloseWindow(); onExit(); };

			// Launched with a connect address: straight to the connection window (as the engine panel does)
			if (directConnectEndPoint != null)
			{
				widget.Visible = false;
				Game.RunAfterTick(() =>
				{
					OpenDirectConnect(directConnectEndPoint);
					widget.Visible = true;
				});
			}
		}

		void OpenDirectConnect(ConnectionTarget endPoint)
		{
			Ui.OpenWindow("DIRECTCONNECT_PANEL", new WidgetArgs
			{
				{ "openLobby", OpenLobby },
				{ "onExit", DoNothing },
				{ "directConnectEndPoint", endPoint },
			});
		}

		void OpenLobby()
		{
			// Close the multiplayer window
			Ui.CloseWindow();

			void OnLobbyExit()
			{
				// Open a fresh copy of the multiplayer window
				Ui.OpenWindow("MULTIPLAYER_PANEL", new WidgetArgs
				{
					{ "onStart", onStart },
					{ "onExit", onExit },
					{ "directConnectEndPoint", null },
				});

				Game.Disconnect();

				DiscordService.UpdateStatus(DiscordState.InMenu);
			}

			Game.OpenWindow("SERVER_LOBBY", new WidgetArgs
			{
				{ "onStart", onStart },
				{ "onExit", OnLobbyExit },
				{ "skirmishMode", false }
			});
		}
	}
}
