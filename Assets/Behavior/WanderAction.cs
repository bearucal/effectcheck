using System;
using Unity.Behavior;
using UnityEngine;
using Action = Unity.Behavior.Action;
using Unity.Properties;


//story에 작성한 변수는 자동으로 선언, 추가로 변수가 더 필요하면 직접 타이핑해서 추가

[Serializable, GeneratePropertyBag]
[NodeDescription(name: "Wander", story: "[Self] Navigate To WanderPosition", category: "Action", id: "04234d3e62b06ea7bdbd46c09fcbca30")]
public partial class WanderAction : Action
{
    [SerializeReference] public BlackboardVariable<GameObject> Self;

    //Action 노드의 경우 해당 노드가 실핼될 때 1회 호출되는 OnStart()
    protected override Status OnStart()
    {
        return Status.Running;
    }

    //해당 노드를 실행하는 동안 매 프레임 호출되는 OnUpdate()
    protected override Status OnUpdate()
    {
        return Status.Success;
    }
    //해당 노드를 빠져 나갈 때(종료 할 때) 1회 호출하는 OnEnd()
    protected override void OnEnd()
    {
    }
}

