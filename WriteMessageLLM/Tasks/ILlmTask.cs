using WriteMessageLLM.Llm;

namespace WriteMessageLLM.Tasks;

internal interface ILlmTask<in TInput>
{
    LlmRequest CreateRequest(TInput input);
}
