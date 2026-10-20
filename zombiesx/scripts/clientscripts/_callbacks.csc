// The 1.7 engine calls level_notify with up to three arguments; the prototype fastfile still has
// the one-parameter version ("function called with too many parameters").
level_notify(notify_name, param1, param2)
{
	level notify(notify_name, param1, param2);
}
