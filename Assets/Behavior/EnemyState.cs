using System;
using Unity.Behavior;

[BlackboardEnum]
public enum EnemyState
{
    Idle,
	Patrol,
	Wander,
	Chase,
	Search,
	Attack,
	Return,
	Reset,
	Die
}
