// ZombiesX replacements for maps/_zombiemode_asylum.gsc (merged in at load time).

// stock version indexes initial_spawn_points by player number, which only has 4 entries
coop_player_spawn_placement()
{
	structs = getstructarray( "initial_spawn_points", "targetname" );

	flag_wait( "all_players_connected" );

	if ( flag( "spawn_point_override" ) )
	{
		return;
	}
	players = get_players();
	for ( i = 0; i < players.size; i++ )
	{
		players[i] zx_assign_spawn_point( structs, i, true );
	}

	level thread zx_late_joiner_spawn_points( structs );
}

zx_assign_spawn_point( structs, i, place )
{
	if ( !IsDefined( structs ) || structs.size == 0 )
	{
		return;
	}

	s = structs[ i % structs.size ];
	self.spectator_respawn = s;
	self.respawn_point = s;

	if ( IsDefined( place ) && place )
	{
		self setorigin( zx_spawn_origin( structs, i ) );
		self setplayerangles( s.angles );
	}
}

// Players beyond the map's initial_spawn_points reuse them round-robin and stand beside the
// point (only where a player-sized trace says the spot is free).
zx_spawn_origin( structs, i )
{
	s = structs[ i % structs.size ];
	ring = int( i / structs.size );
	if ( ring == 0 )
	{
		return s.origin;
	}

	yaw = ( ring - 1 ) * 72;
	dir = AnglesToForward( ( 0, yaw, 0 ) );
	want = s.origin + vector_multiply( dir, 40 );
	got = PlayerPhysicsTrace( s.origin + ( 0, 0, 8 ), want + ( 0, 0, 8 ) );
	if ( DistanceSquared( got, want + ( 0, 0, 8 ) ) < 1 )
	{
		return want;
	}
	return s.origin;
}

// assigns a spawn point to players that connect after the initial placement, and moves them there
// when they spawn (the engine's own spawn spot can be outside the opened area)
zx_late_joiner_spawn_points( structs )
{
	level endon( "intermission" );
	for ( ;; )
	{
		level waittill( "connected", player );
		player zx_assign_spawn_point( structs, player GetEntityNumber() );
		player thread zx_place_late_joiner( structs );
	}
}

zx_place_late_joiner( structs )
{
	self endon( "disconnect" );
	self waittill( "spawned_player" );
	self zx_assign_spawn_point( structs, self GetEntityNumber(), true );
}
