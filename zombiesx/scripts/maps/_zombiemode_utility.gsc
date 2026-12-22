// ZombiesX additions to maps/_zombiemode_utility.gsc (merged in at load time).
//
// Game settings of the host, read from dvars (command line "+set zx_... N", later set by the
// launcher). The stock scripts call these through regex substitutions in substitutions.txt, with
// the full path maps\_zombiemode_utility::, so scripts that don't include this file work too.
// An unset dvar keeps the stock value.
//
//   zx_zombie_health       zombie (and dog) health in % of the stock value     0..500, 100
//   zx_zombies_base        zombies per round for the first player (stock 24)   0..1000
//   zx_zombies_per_player  zombies per round for each further player (stock 6) 0..128
//   zx_zombies_alive       zombies alive at the same time                      1..32, 32
//   zx_zombie_speed        0 stock (faster each round), 1 walk, 2 run, 3 sprint
//   zx_zombie_speed_scale  how fast the stock speed rises, in %                0..500, 100
//   zx_zombie_animrate     movement animation speed in %                       25..300, 100
//   zx_spawn_delay         delay between spawns in % of the stock delay        0..500, 100
//   zx_start_round         round the game starts at                            1..255, 1
//   zx_start_points        points every player starts with (stock 500)
//   zx_points_scale        points earned, in %                                 0..1000, 100
//   zx_player_health       player health in % (also scales Juggernog)          10..1000, 100

zx_setting( name, def, lo, hi )
{
	if ( GetDvar( name ) == "" )
	{
		return def;
	}
	v = GetDvarInt( name );
	if ( v < lo )
	{
		v = lo;
	}
	if ( v > hi )
	{
		v = hi;
	}
	return v;
}

zx_zombie_health( health )
{
	h = int( health * zx_setting( "zx_zombie_health", 100, 0, 500 ) / 100 );
	if ( h < 1 )
	{
		h = 1;
	}
	return h;
}

// the engine has 32 actor slots
zx_zombies_alive_max()
{
	// the engine holds zx_actorcap actors (ZombiesX DLL; 32 in the stock game), dogs included
	cap = getdvarint( "zx_actorcap" );
	if ( cap < 32 )
		cap = 32;
	n = zx_setting( "zx_zombies_alive", 32, 1, cap );
	// The script VM has 65536 values and running out ends the game; a zombie takes ~450. With
	// less than zx_vars_reserve left, no more zombies than are alive now.
	if ( zx_vars_free() < zx_setting( "zx_vars_reserve", 6000, 0, 30000 ) )
	{
		alive = get_enemy_count();
		if ( alive < n )
			n = alive;
	}
	return n;
}

// SetAILimit( n ) allows a spawn while at most n actors exist (n + 1 after it). Unset
// zx_zombies_alive keeps the map's own limit.
zx_ai_limit( stock )
{
	if ( GetDvar( "zx_zombies_alive" ) == "" )
		return stock;
	cap = getdvarint( "zx_actorcap" );
	if ( cap < 32 )
		cap = 32;
	n = zx_zombies_alive_max();
	if ( n > cap - 1 )
		n = cap - 1;
	return n;
}

zx_spawn_delay( delay )
{
	d = delay * zx_setting( "zx_spawn_delay", 100, 0, 500 ) * 0.01;
	if ( d < 0.05 )
	{
		d = 0.05;
	}
	return d;
}

// replaces "randomintrange( level.zombie_move_speed, level.zombie_move_speed + 35 )" in
// set_run_speed(): up to 35 walks, up to 70 runs, above sprints
zx_run_speed_roll()
{
	switch ( zx_setting( "zx_zombie_speed", 0, 0, 3 ) )
	{
	case 1:
		return 1;
	case 2:
		return 50;
	case 3:
		return 100;
	}
	speed = int( level.zombie_move_speed * zx_setting( "zx_zombie_speed_scale", 100, 0, 500 ) / 100 );
	return randomintrange( speed, speed + 35 );
}

// self = zombie, after set_run_speed()
zx_apply_zombie_settings()
{
	rate = zx_setting( "zx_zombie_animrate", 100, 25, 300 );
	if ( rate != 100 )
	{
		self.moveplaybackrate = rate * 0.01;
	}
	if ( GetDvarInt( "zx_debug_zombies" ) )
	{
		self thread zx_debug_zombie();
	}
}

// testing aid: what a zombie ended up with, a moment after spawning
zx_debug_zombie()
{
	self endon( "death" );
	wait( 1 );
	zx_log( "zx: zombie " + self GetEntityNumber() + " health " + self.health + "/" + self.maxhealth + ", " + self.zombie_move_speed + ", moveplaybackrate " + self.moveplaybackrate );
}

zx_points_scale()
{
	return zx_setting( "zx_points_scale", 100, 0, 1000 ) * 0.01;
}

// Called once in round_start() after "level.first_round = true".
zx_on_game_start()
{
	zx_apply_start_round();
	level thread zx_player_health_watch();
	level thread zx_hud_counters();
	if ( GetDvarInt( "zx_debug_zombies" ) )
		level thread zx_debug_alive();
}

// The on-screen counters each player can turn on in the launcher. The numbers travel in two
// invisible hud elems (marked by these sort values) to every player; the ZombiesX DLL of each
// player draws them with a label in the player's language (ZX_Hud.cpp).
zx_hud_counters()
{
	alive = NewHudElem();
	alive.alpha = 0;
	alive.sort = 7731;
	left = NewHudElem();
	left.alpha = 0;
	left.sort = 7732;
	for ( ;; )
	{
		n = get_enemy_count();
		total = 0;
		if ( IsDefined( level.zombie_total ) )
			total = level.zombie_total;
		alive SetValue( n );
		left SetValue( n + total );
		wait 0.25;
	}
}

// test aid: logs how many AI are alive (the engine's actor limit)
zx_debug_alive()
{
	most = 0;
	for ( ;; )
	{
		// zx_debug_zombies 2: spawn even where a player sees the spawner or it's blocked (tests)
		if ( GetDvarInt( "zx_debug_zombies" ) == 2 && IsDefined( level.enemy_spawns ) )
			for ( i = 0; i < level.enemy_spawns.size; i++ )
				level.enemy_spawns[i].script_forcespawn = true;
		wait 1;
		n = get_enemy_count();
		if ( n > most )
			most = n;
		zx_log( "zx: alive " + n + " (most " + most + ", limit " + zx_zombies_alive_max() + ", engine " + GetDvarInt( "zx_actorcap" ) + ", vars free " + zx_vars_free() + "), to spawn " + level.zombie_total );
	}
}

// Starting at round N sets up what
// rounds 1..N-1 would have: health (round_think raises it for round N itself), move speed and
// spawn delay.
zx_apply_start_round()
{
	n = zx_setting( "zx_start_round", 1, 1, 255 );
	zx_log( "zx: settings: health " + zx_setting( "zx_zombie_health", 100, 0, 500 ) + "%, zombies " + level.zombie_vars["zombie_max_ai"] + " + " + level.zombie_vars["zombie_ai_per_player"] + " per player, alive " + zx_zombies_alive_max() + ", speed " + zx_setting( "zx_zombie_speed", 0, 0, 3 ) + " (scale " + zx_setting( "zx_zombie_speed_scale", 100, 0, 500 ) + "%, anim " + zx_setting( "zx_zombie_animrate", 100, 25, 300 ) + "%), spawn delay " + zx_setting( "zx_spawn_delay", 100, 0, 500 ) + "%, start round " + n + ", start points " + level.zombie_vars["zombie_score_start"] + ", points " + zx_setting( "zx_points_scale", 100, 0, 1000 ) + "%, player health " + zx_setting( "zx_player_health", 100, 10, 1000 ) + "%" );
	if ( n <= 1 )
	{
		return;
	}

	for ( r = 2; r < n; r++ )
	{
		if ( r >= 10 )
		{
			level.zombie_health += int( level.zombie_health * level.zombie_vars["zombie_health_increase_percent"] );
		}
		else
		{
			level.zombie_health = int( level.zombie_health + level.zombie_vars["zombie_health_increase"] );
		}
	}
	for ( r = 1; r < n; r++ )
	{
		timer = level.zombie_vars["zombie_spawn_delay"];
		if ( timer < 0.08 )
		{
			timer = 0.08;
		}
		level.zombie_vars["zombie_spawn_delay"] = timer * 0.95;
	}
	level.zombie_move_speed = ( n - 1 ) * 8;
	level.round_number = n;
	level.first_round = false;
}

// Player health: whenever the scripts or the engine set a player's maxhealth (spawn: 100,
// Juggernog: 160, perk lost: 100, custom maps: anything), that value is taken as the base and
// replaced by base * zx_player_health %. The current health is scaled the same way.
zx_player_health_watch()
{
	pct = zx_setting( "zx_player_health", 100, 10, 1000 );
	if ( pct == 100 )
	{
		return;
	}
	level endon( "intermission" );
	for ( ;; )
	{
		players = get_players();
		for ( i = 0; i < players.size; i++ )
		{
			p = players[i];
			if ( IsDefined( p.zx_maxhealth ) && p.maxhealth == p.zx_maxhealth )
			{
				continue;
			}
			base = p.maxhealth;
			if ( base <= 0 )
			{
				continue; // connecting, not spawned yet
			}
			want = int( base * pct / 100 );
			if ( want < 1 )
			{
				want = 1;
			}
			health = p.health;
			if ( health >= base )
			{
				health = want;
			}
			else
			{
				health = int( health * pct / 100 );
				if ( health < 1 )
				{
					health = 1;
				}
			}
			p.maxhealth = want;
			p.health = health;
			p.zx_maxhealth = want;
			if ( GetDvarInt( "zx_debug_zombies" ) )
			{
				zx_log( "zx: player " + p GetEntityNumber() + " maxhealth " + base + " -> " + want + ", health " + p.health );
			}
		}
		wait( 0.25 );
	}
}

// after round_spawning() has set level.zombie_total
zx_round_info( total )
{
	zx_log( "zx: round " + level.round_number + ": " + total + " to spawn, zombie health " + zx_zombie_health( level.zombie_health ) + ", move speed " + level.zombie_move_speed + ", spawn delay " + zx_spawn_delay( level.zombie_vars["zombie_spawn_delay"] ) );
}
