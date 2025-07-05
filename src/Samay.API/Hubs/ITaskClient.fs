namespace Samay.API.Hubs

open System.Threading.Tasks

/// <summary>
/// Interface defining the client-side methods for task updates via SignalR
/// </summary>
type ITaskClient =
    /// <summary>
    /// Called when a new task is created
    /// </summary>
    /// <param name="task">The newly created task</param>
    abstract member TaskCreated : task:Samay.API.Models.Task -> System.Threading.Tasks.Task
    
    /// <summary>
    /// Called when a task is updated
    /// </summary>
    /// <param name="task">The updated task</param>
    abstract member TaskUpdated : task:Samay.API.Models.Task -> System.Threading.Tasks.Task
    
    /// <summary>
    /// Called when a task's status changes
    /// </summary>
    /// <param name="taskId">The ID of the task</param>
    /// <param name="status">The new status</param>
    abstract member TaskStatusChanged : taskId:string * status:string -> System.Threading.Tasks.Task
    
    /// <summary>
    /// Called when a task is deleted
    /// </summary>
    /// <param name="taskId">The ID of the deleted task</param>
    abstract member TaskDeleted : taskId:string -> System.Threading.Tasks.Task
    
    /// <summary>
    /// Called when a task is cancelled
    /// </summary>
    /// <param name="taskId">The ID of the cancelled task</param>
    abstract member TaskCancelled : taskId:string -> System.Threading.Tasks.Task
    
    /// <summary>
    /// Called when a task's progress is updated
    /// </summary>
    /// <param name="taskId">The ID of the task</param>
    /// <param name="progress">The new progress percentage</param>
    abstract member TaskProgressUpdated : taskId:string * progress:int -> System.Threading.Tasks.Task
    
    /// <summary>
    /// Called when a general task event occurs
    /// </summary>
    /// <param name="taskEvent">The task event</param>
    abstract member TaskEvent : taskEvent:Samay.API.Models.TaskEvent -> System.Threading.Tasks.Task
    
    /// <summary>
    /// Generic method for sending custom messages to clients
    /// </summary>
    /// <param name="method">The method name</param>
    /// <param name="args">The arguments</param>
    abstract member SendAsync : method:string * [<System.ParamArray>] args:obj array -> System.Threading.Tasks.Task