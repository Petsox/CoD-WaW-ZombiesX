// ZombiesX replacements for maps/_callbackglobal.gsc (merged in at load time).

// stock version only creates breadcrumbs for 4 players
Player_BreadCrumb_Reset( position, angles )
{
	if( !IsDefined( angles ) )
	{
		angles = ( 0, 0, 0 );
	}

	level.playerPrevOrigin0 = position;
	level.playerPrevOrigin1 = position;

	if( !IsDefined( level._player_breadcrumbs ) )
	{
		level._player_breadcrumbs = [];

		for( i = 0; i < ZX_MAX_PLAYERS; i++ )
		{
			level._player_breadcrumbs[i] = [];

			for( j = 0; j < 4; j++ )
			{
				level._player_breadcrumbs[i][j] = SpawnStruct();
			}
		}
	}

	for( i = 0; i < ZX_MAX_PLAYERS; i++ )
	{
		for( j = 0; j < 4; j++ )
		{
			level._player_breadcrumbs[i][j].pos = position;
			level._player_breadcrumbs[i][j].ang = angles;
		}
	}
}
